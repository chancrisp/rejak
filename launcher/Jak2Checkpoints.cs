using System.IO;
using System.Numerics;

namespace ReJak.Launcher;

public static class Jak3Checkpoints
{
    public static readonly IReadOnlyList<DebugLevel> Levels = TravelMenu.Read("rejak-menu-jak3.gc", "Jak 3");
    private static readonly HashSet<string> Ids =
        new(Levels.SelectMany(level => level.Spots).Select(spot => spot.Id), StringComparer.Ordinal);

    public static bool Contains(string? id) => id is not null && Ids.Contains(id);
}

public static class Jak2Checkpoints
{
    public static readonly IReadOnlyList<DebugLevel> Levels = TravelMenu.Read("rejak-menu.gc", "Jak II");
    private static readonly HashSet<string> Ids =
        new(Levels.SelectMany(level => level.Spots).Select(spot => spot.Id), StringComparer.Ordinal);

    public static bool Contains(string? id) => id is not null && Ids.Contains(id);

    // Courses reuse Travel start points. Keep the original Travel list and its first selection intact.
    internal static readonly IReadOnlyList<Jak2Trial> Courses =
    [
        new(new("prison-start", "Prison Catwalk"), 1, 8, 1100, 1600, 2300, new(474.22198f, 8.41790f, 67.267f)),
        new(new("ctysluma-start", "Slums Circuit"), 2, 11, 1900, 2800, 4200, new(1062.23267f, 8.14556f, 221.911f)),
    ];
    internal static readonly DebugLevel TimeTrials = new("Time Trials", [.. Courses.Select(course => course.Start)]);
    internal static readonly IReadOnlyList<DebugLevel> ReimaginedLevels = [Levels[0], TimeTrials, .. Levels.Skip(1)];
}

// Course targets and rounding match game/external/jak2_trials.cpp. Times shown in the menu are centiseconds.
internal sealed record Jak2Trial(DebugCheckpoint Start, int Id, int Gates, int Gold, int Silver, int Bronze, Vector3 Spawn)
{
    internal static string Time(int cs) => FormattableString.Invariant($"{cs / 6000}:{cs / 100 % 60:00}.{cs % 100:00}");

    internal string? Medal(int cs) => cs <= Gold ? "Gold" : cs <= Silver ? "Silver" : cs <= Bronze ? "Bronze" : null;

    internal int? ReadBest(string debugProfile)
    {
        // Only the runtime writes records. Match Run::restore without keeping a copy of the ghost.
        try
        {
            var dir = new DirectoryInfo(debugProfile);
            foreach (var part in new[] { "OpenGOAL", "jak2", "trials" })
            {
                if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
                dir = new DirectoryInfo(Path.Combine(dir.FullName, part));
            }
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var file = new FileInfo(Path.Combine(dir.FullName, Start.Id + ".rjt"));
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            using var reader = new BinaryReader(file.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));
            if (!reader.ReadBytes(4).AsSpan().SequenceEqual("RJT1"u8) || reader.ReadUInt32() != Id) return null;
            uint ticks = reader.ReadUInt32(), gates = reader.ReadUInt32(), samples = reader.ReadUInt32();
            if (ticks is 0 or > 1_080_000 || gates != Gates || samples is < 2 or > 108_002 ||
                reader.BaseStream.Length != 20L + 4L * gates + 16L * samples) return null;
            uint last = 0;
            for (int i = 0; i < Gates; ++i)
            {
                uint split = reader.ReadUInt32();
                if (split < last || split > ticks) return null;
                last = split;
            }
            if (last != ticks) return null;
            for (int i = 0; i < samples; ++i)
            {
                uint tick = reader.ReadUInt32();
                var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                if (!(pos.LengthSquared() < 1e12f) || tick > ticks) return null;
                if (i == 0 ? tick != 0 || Vector3.DistanceSquared(pos, Spawn) > 144f : tick <= last) return null;
                last = tick;
            }
            return last == ticks ? (int)((ticks + 2) / 3) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Read the same Travel entries that are compiled into the developer menu.</summary>
internal static class TravelMenu
{
    internal static List<DebugLevel> Read(string resource, string game)
    {
        using var file = typeof(TravelMenu).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"{game}'s Travel menu is missing.");
        using var reader = new StreamReader(file);
        var levels = new List<DebugLevel>();
        var spots = new List<DebugCheckpoint>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? name = null;
        var travel = false;
        while (reader.ReadLine()?.Trim() is { } line)
        {
            if (line == "(menu \"Travel\"") { travel = true; continue; }
            if (!travel || line.Length == 0 || line.StartsWith(";;", StringComparison.Ordinal)) continue;
            if (line.StartsWith("(function \"Retry spot\" #f ", StringComparison.Ordinal))
            {
                AddLevel();
                if (levels.Count == 0) break;
                return levels;
            }
            var parts = line.Split('"');
            if (parts is ["(menu ", { Length: > 0 } area, ""])
            {
                AddLevel();
                name = area;
            }
            else if (name is not null && parts is ["(function ", { Length: > 0 } label, " ", { Length: > 0 } id, var action]
                     && action.TrimEnd(')') == " dm-rejak-travel" && seen.Add(id)
                     && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
                spots.Add(new(id, label));
            else
                throw new InvalidDataException($"Invalid {game} Travel entry in {name}.");
        }
        throw new InvalidDataException($"{game}'s Travel menu is incomplete.");

        void AddLevel()
        {
            if (name is null) return;
            if (spots.Count == 0) throw new InvalidDataException($"No {game} checkpoints in {name}.");
            levels.Add(new(name, [.. spots]));
            spots.Clear();
        }
    }
}
