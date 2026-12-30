using System.IO;
using System.Text.Json;

namespace ReJak.Launcher;

internal sealed record Mission(int Task, string Id, string Name, string Checkpoint, string Node);
internal sealed record GameJournal(Dictionary<string,string> Routes, Mission[] Missions)
{
    public static GameJournal Read(string folder)
    {
        var data = JsonSerializer.Deserialize<GameJournal>(File.ReadAllBytes(Path.Combine(folder,"journal.json")));
        if (data?.Routes is null || data.Missions is null || data.Missions.Any(m => m is null
            || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Name)))
            throw new InvalidDataException("The mission index is missing.");
        return data;
    }

    public string Location(CampaignBank bank, IEnumerable<AtlasArea> areas)
    {
        if (bank.NewGame) return "New game";
        Routes.TryGetValue(bank.Checkpoint, out var room);
        return areas.FirstOrDefault(a => a.Markers.Any(m => m.Room == room))?.Title ??
               Missions.FirstOrDefault(m => m.Checkpoint == bank.Checkpoint)?.Name ??
               System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(bank.Checkpoint.Replace('-', ' '));
    }
}

internal sealed record CampaignSlot(int Number, CampaignBank? Save, string? Source, bool Occupied, bool Damaged)
{
    public string Name => $"Slot {Number}";

    public static string DirectoryName(GameTitle title) => title switch
    {
        GameTitle.Jak1 => "BASCUS-97124AYBABTU!",
        GameTitle.Jak2 => "BASCUS-97265AYBABTU!",
        GameTitle.Jak3 => "BASCUS-97330AYBABTU!",
        _ => throw new ArgumentOutOfRangeException(nameof(title))
    };

    public static string Folder(string profile, GameTitle title)
        => Path.Combine(profile, "OpenGOAL", title.Id(), "saves", DirectoryName(title));

    internal static byte[] ReadBank(string file, GameTitle title)
    {
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length != CampaignBank.Size(title))
            throw new InvalidDataException($"Select an OpenGOAL {title.Label()} save.");
        var bytes = new byte[input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    public static CampaignSlot[] Read(string folder, GameTitle title)
    {
        var slots = new CampaignSlot[4];
        for (int i = 0; i < slots.Length; i++)
        {
            var slot = new CampaignSlot(i+1, null, null, false, false);
            for (int j = 0; j < 2; j++)
            {
                var file = Path.Combine(folder, $"bank{2*i+j}.bin");
                try
                {
                    var data = ReadBank(file, title);
                    var bank = new CampaignBank(title, data);
                    if (slot.Save is null || bank.Revision >= slot.Save.Revision)
                        slot = new(i+1, bank, file, true, slot.Damaged);
                }
                catch (Exception e) when (e is DirectoryNotFoundException or FileNotFoundException) { }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    slot = slot with { Occupied = true, Damaged = true };
                }
            }
            slots[i] = slot;
        }
        return slots;
    }
}

// A preview captures precisely the bytes the player inspected. This is a
// one-way copy, never a change to the source slot or a save-format conversion.
internal sealed class SaveImport
{
    readonly byte[] sourceBytes;
    public string Source { get; }
    public CampaignBank Save { get; }
    public int Destination { get; }
    readonly string profile;

    public SaveImport(string file, GameTitle title, GameJournal journal, string profilePath, bool reimagined)
    {
        Source = Path.GetFullPath(file);
        profile = Path.GetFullPath(profilePath);
        sourceBytes = CampaignSlot.ReadBank(Source, title);
        Save = new CampaignBank(title, sourceBytes);
        if (!journal.Routes.TryGetValue(Save.Checkpoint, out var room) || room == "sunspire" && !reimagined)
            throw new InvalidDataException("This checkpoint is unavailable in this edition.");
        Save.CheckImportLayout();
        CheckFolder();
        var directory = DirectoryPath;
        if (Source.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("This save is already in the selected profile.");
        Destination = CampaignSlot.Read(directory, title).FirstOrDefault(s => !s.Occupied)?.Number
            ?? throw new IOException("All four slots are occupied. No saves were changed.");
    }

    string DirectoryPath => CampaignSlot.Folder(profile, Save.Game);

    void CheckFolder()
    {
        var boundary = Path.GetDirectoryName(profile);
        for (var current = new DirectoryInfo(DirectoryPath); current is not null &&
             !string.Equals(current.FullName, boundary, StringComparison.OrdinalIgnoreCase); current = current.Parent)
        {
            if (current.LinkTarget is not null || File.Exists(current.FullName) ||
                current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Choose a local profile without redirected folders.");
        }
    }

    void EnsureEmpty()
    {
        CheckFolder();
        if (CampaignSlot.Read(DirectoryPath, Save.Game)[Destination-1].Occupied)
            throw new IOException("That slot changed. Open the import preview again.");
    }

    public void Copy()
    {
        if (!CampaignSlot.ReadBank(Source, Save.Game).AsSpan().SequenceEqual(sourceBytes))
            throw new IOException("The source changed. Open the import preview again.");
        EnsureEmpty();
        Directory.CreateDirectory(DirectoryPath);
        EnsureEmpty();
        var target = Path.Combine(DirectoryPath, $"bank{(Destination-1)*2}.bin");
        var pending = Path.Combine(DirectoryPath, $".import-{Guid.NewGuid():N}.pending");
        using (var writer = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            writer.Write(sourceBytes);
            writer.Flush(flushToDisk: true);
        }
        if (!CampaignSlot.ReadBank(pending, Save.Game).AsSpan().SequenceEqual(sourceBytes))
            throw new IOException("The new copy could not be verified. No slot was filled.");
        EnsureEmpty();
        File.Move(pending, target, overwrite: false);
    }
}
