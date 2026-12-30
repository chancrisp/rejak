using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ReJak.Launcher;

internal enum AtlasKind { Loose, Container, Cache, Gnawer, Fly, Cell, Bonus }

internal sealed record AtlasMarker(AtlasKind Kind, string Name, int Id, string Room,
    double X, double Y, double Z, int Total, int Task, int Bit)
{
    internal bool IsOrb => Kind is not (AtlasKind.Cell or AtlasKind.Fly);
    internal bool Hidden => Kind is AtlasKind.Cache or AtlasKind.Container or AtlasKind.Gnawer or AtlasKind.Bonus;
}

internal sealed record AtlasObjective(int Task, string Name);

internal sealed record AtlasArea(string Id, string Title, double[] Bounds, AtlasMarker[] Markers, AtlasObjective[] Objectives)
{
    public bool IsBonus => Id == "sunspire";
    public int OrbCount => Markers.Sum(p => p.IsOrb ? p.Total : 0);
    public int FlyCount => Markers.Count(p => p.Kind == AtlasKind.Fly);
}

internal static class AtlasIndex
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        IgnoreReadOnlyProperties = true,
        Converters = { new JsonStringEnumConverter<AtlasKind>(allowIntegerValues: false) }
    };

    public static AtlasArea[] Read(string folder, GameTitle title, bool reimagined)
    {
        var areas = JsonSerializer.Deserialize<AtlasArea[]>(File.ReadAllBytes(Path.Combine(folder,"atlas.json")), Options);
        if (areas is not { Length: > 0 and <= 128 } ||
            areas.Any(a => a is null || string.IsNullOrWhiteSpace(a.Id) || !a.Id.All(char.IsAsciiLetterOrDigit)
                || string.IsNullOrWhiteSpace(a.Title) || a.Markers is not { Length: > 0 and < 2048 }
                || a.Objectives is null || a.Bounds is not { Length: 4 } || a.Bounds.Any(n => !double.IsFinite(n))
                || a.Bounds[2] <= 0 || a.Bounds[3] <= 0 || a.Markers.Any(m => m is null
                    || m.Total is < 1 or > 200 || m.Bit is < 0 or > 7 || string.IsNullOrWhiteSpace(m.Name)
                    || !double.IsFinite(m.X + m.Y + m.Z)))
            || areas.Where(a => !a.IsBonus).Sum(a => a.OrbCount) != (title switch
                { GameTitle.Jak1 => 2000, GameTitle.Jak2 => 95, _ => 169 }))
            throw new InvalidDataException("This atlas does not match the selected game.");
        return areas.Where(a => !a.IsBonus || reimagined && title == GameTitle.Jak1).ToArray();
    }
}

internal sealed class AtlasProgress
{
    // Entity records use a full 32-bit actor ID. Especially in Jak 3, narrowing
    // the key to a ushort can silently mark a different pickup as collected.
    readonly record struct Entry(ulong User, ushort Status)
    {
        public bool Finished => (Status & (4 | 64)) != 0;
    }
    readonly Dictionary<int, Entry> entities = [];
    readonly Entry[] tasks = [];
    public CampaignBank? Bank { get; }
    public int WorldOrbs { get; }
    public int WorldTotal { get; }
    public int RewardTotal { get; }
    public int? RewardOrbs { get; }
    public bool Consistent { get; }

    public AtlasProgress(GameTitle title, AtlasArea[] areas, CampaignBank? bank)
    {
        Bank = bank;
        if (bank is { NewGame: false })
        {
            var actors = bank.Tags[301];
            for (int i = 0; i < actors.Count; i++)
            {
                var row = actors.Data[(16*i)..];
                entities[ReadInt32LittleEndian(row[12..])] = ReadEntry(row);
            }
            var task = bank.Tags[300];
            tasks = new Entry[task.Count];
            for (int i = 0; i < tasks.Length; i++) tasks[i] = ReadEntry(task.Data[(16*i)..]);
        }
        var original = areas.Where(a => !a.IsBonus).ToArray();
        WorldOrbs = original.Sum(Orbs);
        WorldTotal = original.Sum(a => a.OrbCount);
        RewardTotal = (title switch { GameTitle.Jak1 => 2000, GameTitle.Jak2 => 286, _ => 600 }) - WorldTotal;
        if (bank is null) return;
        var awards = bank.Orbs - WorldOrbs;
        if (title == GameTitle.Jak1)
        {
            // Reimagined maintains its own tally outside the original 16 levels.
            Consistent = bank.Tags.TryGetValue(204, out var counts) && counts.Data.Length >= original.Length
                && original.Select((a,i) => Orbs(a) == counts.Data[i]).All(b => b)
                && original.Sum(Flies) == bank.Flies && original.Sum(Cells) == bank.Cells;
        }
        else if (awards >= 0 && awards <= RewardTotal)
        {
            Consistent = true;
            RewardOrbs = awards;
        }
    }

    static Entry ReadEntry(ReadOnlySpan<byte> row) => new(ReadUInt64LittleEndian(row),
                                                            ReadUInt16LittleEndian(row[8..]));
    Entry Task(int task) => (uint)task < tasks.Length ? tasks[task] : default;
    public bool Complete(AtlasArea area, int task) => area.IsBonus
        ? entities.GetValueOrDefault(task).Finished
        : (Task(task).Status & 0x100) != 0;

    public int Taken(AtlasMarker p)
    {
        var e = entities.GetValueOrDefault(p.Id);
        var value = p.Kind switch
        {
            AtlasKind.Cell => p.Room == "sunspire" ? (e.Finished ? 1 : 0) : ((Task(p.Task).Status >> 8) & 1),
            AtlasKind.Fly => p.Room == "sunspire" ? (e.Finished ? 1 : 0) : (int)(Task(p.Task).User >> (8+p.Bit) & 1),
            AtlasKind.Cache => (int)(e.User & 0xffff),
            AtlasKind.Container => (int)(e.User >> 8 & 255),
            // While the Lurker is living the mask is zero. After defeat the bits
            // stand for the uncollected orbs, one per section of its path.
            AtlasKind.Gnawer => (e.Status & 64) != 0 ? p.Total - BitOperations.PopCount(e.User & 65535) : 0,
            AtlasKind.Bonus => e.Finished ? p.Total : 0,
            _ => (e.Status & 4) != 0 ? p.Total : 0
        };
        return Math.Clamp(value, 0, p.Total);
    }

    public int Orbs(AtlasArea a) => a.Markers.Sum(m => m.IsOrb ? Taken(m) : 0);
    public int Flies(AtlasArea a) => a.Markers.Sum(m => m.Kind == AtlasKind.Fly ? Taken(m) : 0);
    public int Cells(AtlasArea a) => a.Objectives.Count(c => Complete(a, c.Task));
}
