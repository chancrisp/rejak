using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ReJak.Launcher;

/// <summary>A setup problem in two short lines: what happened, then what to do about it.</summary>
public sealed class SetupException(string problem, string advice, Exception? inner = null)
    : IOException($"{problem}. {advice}.", inner)
{
    public string Problem { get; } = problem;
    public string Advice { get; } = advice;
}

/// <summary>
/// Reads just enough of a PS2 disc image to tell which game it holds and whether any of it is missing.
/// The importer still checks every file, so an altered copy is caught there.
/// </summary>
public static partial class DiscImage
{
    private const int Sector = 2048;
    private const int VolumeSector = 16;
    private const int MaxFolder = 1 << 20; // Jak 1's largest folder listing is under 16 KB.
    private const int MaxFolders = 256;

    // The four Jak 1 releases in decompiler/extractor/extractor_util.cpp.
    private static readonly HashSet<string> Jak1 = ["SCUS-97124", "SCES-50361", "SCPS-15021", "SCPS-56003"];

    private static readonly Dictionary<string, string> Others = new()
    {
        ["SCUS-97265"] = "Jak II", ["SCES-51608"] = "Jak II", ["SCPS-15057"] = "Jak II", ["SCKA-20010"] = "Jak II",
        ["SCUS-97330"] = "Jak 3", ["SCUS-97516"] = "Jak 3", ["SCES-52460"] = "Jak 3", ["SCKA-20040"] = "Jak 3",
        ["SCUS-97429"] = "Jak X", ["SCUS-97574"] = "Jak X", ["SCES-53286"] = "Jak X",
    };

    [GeneratedRegex(@"BOOT2\s*=\s*cdrom0:\\*([A-Z]{4})_(\d{3})\.(\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex BootFile();

    /// <summary>Check the disc layout and game before handing the image to the validating importer.</summary>
    public static string Check(string path, bool jak2 = false) => Check(path, jak2 ? GameTitle.Jak2 : GameTitle.Jak1);

    public static string Check(string path, GameTitle title)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Check(file, title);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException and not SetupException)
        {
            throw new SetupException("Windows couldn't open that file",
                "Close anything that is using it and try again", error);
        }
    }

    public static string Check(Stream file, bool jak2 = false) => Check(file, jak2 ? GameTitle.Jak2 : GameTitle.Jak1);

    public static string Check(Stream file, GameTitle title)
    {
        var advice = $"Choose the ISO of your {title.Label()} disc";
        SetupException NotADisc() => new("That isn't a PS2 disc image", advice);
        var volume = Read(file, VolumeSector * (long)Sector, Sector);
        if (volume is null || volume[0] != 1 || !volume.AsSpan(1, 5).SequenceEqual("CD001"u8))
            throw NotADisc();

        long end = 0;
        (long Start, int Length)? settings = null;
        var folders = new Queue<(long Start, int Length)>([Extent(volume.AsSpan(156))]);
        for (int seen = 0; folders.TryDequeue(out var folder); seen++)
        {
            if (seen == MaxFolders || folder.Length is <= 0 or > MaxFolder)
                throw NotADisc();
            end = Math.Max(end, folder.Start + folder.Length);
            var listing = Read(file, folder.Start, folder.Length);
            if (listing is null)
                break; // Past the end of the file, reported below.
            for (int at = 0; at < listing.Length;)
            {
                int size = listing[at];
                if (size == 0)
                {
                    at = (at / Sector + 1) * Sector; // Entries never cross a sector.
                    continue;
                }
                if (size < 34 || at + size > listing.Length || 33 + listing[at + 32] > size)
                    throw NotADisc();
                var entry = listing.AsSpan(at, size);
                var name = Encoding.ASCII.GetString(entry.Slice(33, entry[32]));
                var extent = Extent(entry);
                at += size;
                if (name is "\0" or "\u0001")
                    continue; // This folder and its parent.
                if ((entry[25] & 2) != 0)
                    folders.Enqueue(extent);
                else if (seen == 0 && name.StartsWith("SYSTEM.CNF", StringComparison.OrdinalIgnoreCase))
                    settings = extent;
                end = Math.Max(end, extent.Start + extent.Length);
            }
        }

        var boot = settings is { } cnf ? Read(file, cnf.Start, Math.Min(cnf.Length, Sector)) : null;
        var match = boot is null ? Match.Empty : BootFile().Match(Encoding.ASCII.GetString(boot));
        var serial = $"{match.Groups[1].Value.ToUpperInvariant()}-{match.Groups[2].Value}{match.Groups[3].Value}";
        if (title == GameTitle.Jak1 && match.Success && Others.TryGetValue(serial, out var other))
            throw new SetupException($"That's {other}", "ReJak needs the first game, The Precursor Legacy");
        // A cut-off copy can lose the listing that names the game, so say that first.
        if (end > file.Length)
            throw new SetupException("This ISO is incomplete", "Copy it from your disc again");
        if (!match.Success)
            throw NotADisc();
        var detected = Jak1.Contains(serial) ? "Jak 1" : Others.GetValueOrDefault(serial);
        if (detected == title.Label()) return serial;
        throw new SetupException(detected is null ? "That's a different PS2 game" : $"That's {detected}", advice);
    }


    /// <summary>Position and length from a folder entry. Both are stored twice; this uses the little-endian copy.</summary>
    private static (long Start, int Length) Extent(ReadOnlySpan<byte> entry) =>
        (BinaryPrimitives.ReadUInt32LittleEndian(entry[2..]) * (long)Sector,
            (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(entry[10..])));

    private static byte[]? Read(Stream file, long start, int length)
    {
        if (start + length > file.Length)
            return null;
        var bytes = new byte[length];
        file.Position = start;
        file.ReadExactly(bytes);
        return bytes;
    }
}
