using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReJak.Launcher;

namespace ReJak.Launcher.Tests;

internal static class TrophyChecks
{
    private sealed record ExpectedTrophy(
        int Id,
        string Title,
        string Tier,
        string Icon,
        string RequiredKeyword,
        string? RequiredNumber);

    // Independently derived from native source and docs:
    // - game/external/rejak_trophies.h (rejak::trophies::Id 1..39)
    // - goal_src/jak1/kernel-defs.gc (pc-trophy-id enum)
    // - game/graphics/trophy_popup.cpp (TROPHIES[] titles, icons, tiers)
    // - goal_src/jak1/engine/game/game-info.gc & baseplat.gc (milestones & trigger)
    // - docs/rejak-windows.md (Local trophies table)
    private static readonly ExpectedTrophy[] ExpectedCatalog =
    [
        new(1,  "Open Sez Me",         "Bronze", "open-sez-me.png",         "door",     null),
        new(2,  "The Orbist",          "Bronze", "the-orbist.png",          "orb",      "100"),
        new(3,  "Buzzin'",             "Bronze", "buzzin.png",              "scout fl", "28"),
        new(4,  "Power Lunch",         "Bronze", "power-lunch.png",         "cell",     "25"),
        new(5,  "Power Chords",        "Silver", "power-chords.png",        "cell",     "50"),
        new(6,  "Maximum Power!",      "Gold",   "maximum-power.png",       "cell",     "101"),
        new(7,  "Buzzed",              "Silver", "buzzed.png",              "scout fl", "49"),
        new(8,  "Totally Buzzed Out!", "Gold",   "totally-buzzed-out.png",  "scout fl", "112"),
        new(9,  "The Orberator",       "Silver", "the-orberator.png",       "orb",      "1000"),
        new(10, "The Super Orberator", "Gold",   "the-super-orberator.png", "orb",      "2000"),
        new(11, "Yee Haw!", "Bronze", "yee-haw.png", "yakow", null),
        new(12, "Hand Over Fish", "Bronze", "hand-over-fish.png", "fish", "200"),
        new(13, "Gimmee That!", "Bronze", "gimmee-that.png", "pelican", null),
        new(14, "Eggs Over Hard", "Bronze", "eggs-over-hard.png", "egg", null),
        new(15, "Pop Goes the Lurker", "Bronze", "pop-goes-the-lurker.png", "balloon", null),
        new(16, "Tonight's Featured Event", "Bronze", "tonights-featured-event.png", "arena", null),
        new(17, "Zoom!", "Bronze", "zoom.png", "fire canyon", null),
        new(18, "Purple Pain", "Bronze", "purple-pain.png", "purple", null),
        new(19, "I Got The Blues", "Bronze", "i-got-the-blues.png", "blue", null),
        new(20, "Twist and Shout", "Bronze", "twist-and-shout.png", "ambush", null),
        new(21, "Hungry?", "Bronze", "hungry.png", "snacks", null),
        new(22, "Zoom Zoom!", "Bronze", "zoom-zoom.png", "mountain", null),
        new(23, "It's Dark in Here", "Bronze", "its-dark-in-here.png", "cave", null),
        new(24, "Zoom, Zoom, Zoom!", "Bronze", "zoom-zoom-zoom.png", "lava", null),
        new(25, "Set Me Free!", "Bronze", "set-me-free.png", "red", null),
        new(26, "No, Set Me Free!", "Bronze", "no-set-me-free.png", "blue", null),
        new(27, "Hey, Set Me Free!", "Bronze", "hey-set-me-free.png", "yellow", null),
        new(28, "Set Me Free Already!", "Bronze", "set-me-free-already.png", "green", null),
        new(29, "Black Thumb", "Silver", "black-thumb.png", "plant", null),
        new(30, "Shiny Happy Steeples", "Silver", "shiny-happy-steeples.png", "beams", null),
        new(31, "Catch as Catch Can", "Silver", "catch-as-catch-can.png", "flying", null),
        new(32, "Green Thumb", "Silver", "green-thumb.png", "plants", null),
        new(33, "Speedy Fast", "Silver", "speedy-fast.png", "record", null),
        new(34, "The Lead Zeppelin", "Silver", "the-lead-zeppelin.png", "tethers", "4"),
        new(35, "De-Klawwed", "Silver", "de-klawwed.png", "klaww", null),
        new(36, "Kerblamm!", "Silver", "kerblamm.png", "crystals", null),
        new(37, "It's Cold Out Here", "Silver", "its-cold-out-here.png", "glacier", "3"),
        new(38, "Battle Hardened", "Gold", "battle-hardened.png", "gol", null),
        new(39, "Top of the Heap", "Platinum", "top-of-the-heap.png", "trophies", "38"),
    ];

    private static List<string> SnapshotTree(string root)
    {
        var entries = new List<string>();
        if (!Directory.Exists(root))
        {
            return entries;
        }

        foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.Ordinal))
        {
            var info = new DirectoryInfo(dir);
            entries.Add($"D|{Path.GetRelativePath(root, dir)}|{info.Attributes}");
        }

        foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.Ordinal))
        {
            var info = new FileInfo(file);
            string hex = Convert.ToHexString(File.ReadAllBytes(file));
            entries.Add($"F|{Path.GetRelativePath(root, file)}|{info.Attributes}|{info.LastWriteTimeUtc.Ticks}|{hex}");
        }

        return entries;
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void ExpectBlocked(string profile)
    {
        try { TrophyStore.Read(profile); }
        catch (IOException) { return; }
        throw new InvalidOperationException($"Unreliable trophy path accepted in {profile}");
    }

    private static void CheckEarned(string profile, params int[] expected)
    {
        var result = TrophyStore.Read(profile);
        Check(result.Count == ExpectedCatalog.Length, "Missing trophies");
        Check(result.Where(t => t.Earned).Select(t => t.Id).SequenceEqual(expected),
            $"Unexpected unlocks in {profile}, expected [{string.Join(", ", expected)}]");
    }

    private static void CheckArt(string root, string assets)
    {
        var local = Directory.CreateDirectory(Path.Combine(root, "icons")).FullName;
        const string icon = "open-sez-me.png";
        var path = Path.Combine(local, icon);
        var source = new Uri(Path.GetFullPath(Path.Combine(assets, "gold.png")));
        var gold = BitmapFrame.Create(source);
        void Override(double x, double y)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(gold, new ScaleTransform(x, y))));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }
        BitmapSource? Read() => TrophyArtwork.Load(local, assets, icon);
        Check(Read()?.PixelWidth == 224, "Missing override should use bundled art");
        Override(.5, .5);
        Check(Read() is { PixelWidth: 112, IsFrozen: true }, "Valid override ignored");
        using (var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(Read()?.PixelWidth == 224, "Busy override should use bundled art");
        Override(.5, 1);
        Check(Read()?.PixelWidth == 224, "Rectangular override accepted");
        Override(.05, .05);
        Check(Read()?.PixelWidth == 224, "Undersized override accepted");
        var png = File.ReadAllBytes(source.LocalPath);
        File.WriteAllBytes(path, png[..(png.Length / 3)]);
        Check(TrophyArtwork.Load(local, local, icon) == null, "Partial PNG accepted");
        Check(Read()?.PixelWidth == 224, "Partial PNG should use bundled art");
    }

    [STAThread]
    public static void Main()
    {
        // The art paths below are relative.
        if (!File.Exists("launcher/TrophyStore.cs"))
            throw new InvalidOperationException("Run this from the repository root.");
        var root = Path.GetFullPath($"out/trophy-checks-{Guid.NewGuid():N}");
        var store = new EditionStore(Path.Combine(root, "profile tests"));
        var faithful = store.ProfilePath(Edition.Faithful);
        var reimagined = store.ProfilePath(Edition.Reimagined);
        var assets = "game/assets/jak1/trophies";
        var initial = TrophyStore.Read(faithful);
        CheckEarned(faithful);
        Check(!Directory.Exists(root), "Reading created the missing profile");
        Check(initial.Count == ExpectedCatalog.Length, "Wrong catalog size");
        foreach (var expected in ExpectedCatalog)
        {
            var item = initial[expected.Id - 1];
            Check((item.Id, item.Title, item.Tier, item.Icon) ==
                (expected.Id, expected.Title, expected.Tier, expected.Icon), $"Catalog mismatch for {expected.Id}");
            Check(File.Exists(Path.Combine(assets, item.Icon)) &&
                  File.Exists(Path.Combine(assets, item.Tier.ToLowerInvariant() + ".png")), $"Missing art for {item.Title}");
            Check(item.Requirement.Contains(expected.RequiredKeyword, StringComparison.OrdinalIgnoreCase) &&
                (expected.RequiredNumber == null ||
                 Regex.Match(item.Requirement.Replace(",", ""), @"\d+").Value == expected.RequiredNumber),
                $"Wrong requirement for {item.Title}");
        }

        string Folder(string profile) => Path.Combine(profile, "OpenGOAL", "jak1", "trophies");
        var dir = Directory.CreateDirectory(Folder(faithful)).FullName;
        CheckEarned(faithful);
        foreach (var name in new[] { "0.trophy", "40.trophy", "-1.trophy", "02.trophy", "4.trophy.bak", "silver.png" })
            File.WriteAllText(Path.Combine(dir, name), "ignored");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "notes")).FullName, "3.trophy"), "");
        File.WriteAllBytes(Path.Combine(dir, "1.trophy"), []);
        File.WriteAllBytes(Path.Combine(dir, "5.trophy"), [0xff, 0, 0x10]);
        using (File.Open(Path.Combine(dir, "5.trophy"), FileMode.Open, FileAccess.Read, FileShare.None))
            CheckEarned(faithful, 1, 5);

        Directory.CreateDirectory(Folder(reimagined));
        for (int id = 1; id <= initial.Count; id++)
        {
            File.WriteAllText(Path.Combine(Folder(reimagined), $"{id}.trophy"), $"rejak-trophy 1 {id}\n");
            CheckEarned(reimagined, Enumerable.Range(1, id).ToArray());
        }
        var snapshot = SnapshotTree(root);
        CheckEarned(faithful + Path.DirectorySeparatorChar, 1, 5);
        CheckEarned(reimagined, Enumerable.Range(1, initial.Count).ToArray());
        Check(snapshot.SequenceEqual(SnapshotTree(root)), "Reading modified profile data");
        Check(initial.All(t => !t.Earned), "Reading changed an earlier snapshot");
        CheckArt(root, assets);
        Directory.CreateDirectory(Path.Combine(dir, "7.trophy"));
        ExpectBlocked(faithful);

        // Test each level independently, with links pointing only to synthetic data.
        foreach (string part in new[] { "", "OpenGOAL", Path.Combine("OpenGOAL", "jak1"), Folder(""),
                                        Path.Combine(Folder(""), "1.trophy") })
        {
            var profile = Path.Combine(root, Guid.NewGuid().ToString("N"));
            var link = Path.TrimEndingDirectorySeparator(Path.Combine(profile, part));
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            var target = Path.Combine(reimagined, part);
            if (part.EndsWith(".trophy")) target = Folder(reimagined);
            using var proc = Process.Start(new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                ArgumentList = { "/d", "/c", "mklink", "/J", link, target },
            })!;
            proc.WaitForExit();
            Check(proc.ExitCode == 0, "Failed to make test junction");
            ExpectBlocked(profile);
            if (part.EndsWith(".trophy")) continue;
            var blocked = Path.Combine(root, Guid.NewGuid().ToString("N"));
            var file = Path.TrimEndingDirectorySeparator(Path.Combine(blocked, part));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "blocked");
            ExpectBlocked(blocked);
        }
        Console.WriteLine($"Passed catalog, artwork, marker, refresh, read-only, isolation and unsafe path checks for all {initial.Count} trophies.");
    }
}
