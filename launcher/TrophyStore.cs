using System.IO;

namespace ReJak.Launcher;

public sealed record Trophy(int Id, string Title, string Tier, string Icon, string Requirement, bool Earned);

/// <summary>Reads the selected campaign's local trophies. Never writes anything.</summary>
public static class TrophyStore
{
    // Keep in sync with Id in game/external/rejak_trophies.h, TROPHIES in game/graphics/trophy_popup.cpp
    // and the milestones in goal_src/jak1/engine/game/game-info.gc.
    private static readonly Trophy[] Catalog =
    [
        new(1, "Open Sez Me", "Bronze", "open-sez-me.png", "Open the Geyser Rock Blue Eco door", false),
        new(2, "The Orbist", "Bronze", "the-orbist.png", "Collect 100 Precursor Orbs", false),
        new(3, "Buzzin'", "Bronze", "buzzin.png", "Rescue 28 Scout Flies", false),
        new(4, "Power Lunch", "Bronze", "power-lunch.png", "Collect 25 Power Cells", false),
        new(5, "Power Chords", "Silver", "power-chords.png", "Collect 50 Power Cells", false),
        new(6, "Maximum Power!", "Gold", "maximum-power.png", "Collect 101 Power Cells", false),
        new(7, "Buzzed", "Silver", "buzzed.png", "Rescue 49 Scout Flies", false),
        new(8, "Totally Buzzed Out!", "Gold", "totally-buzzed-out.png", "Rescue 112 Scout Flies", false),
        new(9, "The Orberator", "Silver", "the-orberator.png", "Collect 1000 Precursor Orbs", false),
        new(10, "The Super Orberator", "Gold", "the-super-orberator.png", "Collect 2000 Precursor Orbs", false),
        new(11, "Yee Haw!", "Bronze", "yee-haw.png", "Herd the Yakows into their pen", false),
        new(12, "Hand Over Fish", "Bronze", "hand-over-fish.png", "Catch 200 pounds of fish", false),
        new(13, "Gimmee That!", "Bronze", "gimmee-that.png", "Recover the pelican's Power Cell", false),
        new(14, "Eggs Over Hard", "Bronze", "eggs-over-hard.png", "Push the Flut Flut egg off the cliff", false),
        new(15, "Pop Goes the Lurker", "Bronze", "pop-goes-the-lurker.png", "Destroy the Balloon Lurkers", false),
        new(16, "Tonight's Featured Event", "Bronze", "tonights-featured-event.png", "Win the Misty Island arena fight", false),
        new(17, "Zoom!", "Bronze", "zoom.png", "Reach the end of Fire Canyon", false),
        new(18, "Purple Pain", "Bronze", "purple-pain.png", "Clear the purple Precursor rings", false),
        new(19, "I Got The Blues", "Bronze", "i-got-the-blues.png", "Clear the blue Precursor rings", false),
        new(20, "Twist and Shout", "Bronze", "twist-and-shout.png", "Survive the Boggy Swamp ambush", false),
        new(21, "Hungry?", "Bronze", "hungry.png", "Protect Farthy's snacks", false),
        new(22, "Zoom Zoom!", "Bronze", "zoom-zoom.png", "Win the Mountain Pass race", false),
        new(23, "It's Dark in Here", "Bronze", "its-dark-in-here.png", "Survive the Snowy Mountain cave", false),
        new(24, "Zoom, Zoom, Zoom!", "Bronze", "zoom-zoom-zoom.png", "Reach the end of the Lava Tube", false),
        new(25, "Set Me Free!", "Bronze", "set-me-free.png", "Free the Red Sage", false),
        new(26, "No, Set Me Free!", "Bronze", "no-set-me-free.png", "Free the Blue Sage", false),
        new(27, "Hey, Set Me Free!", "Bronze", "hey-set-me-free.png", "Free the Yellow Sage", false),
        new(28, "Set Me Free Already!", "Bronze", "set-me-free-already.png", "Free the Green Sage", false),
        new(29, "Black Thumb", "Silver", "black-thumb.png", "Defeat the Dark Eco Plant", false),
        new(30, "Shiny Happy Steeples", "Silver", "shiny-happy-steeples.png", "Reconnect the Eco beams", false),
        new(31, "Catch as Catch Can", "Silver", "catch-as-catch-can.png", "Catch the flying Lurkers", false),
        new(32, "Green Thumb", "Silver", "green-thumb.png", "Cure the infected plants", false),
        new(33, "Speedy Fast", "Silver", "speedy-fast.png", "Beat the Gorge record time", false),
        new(34, "The Lead Zeppelin", "Silver", "the-lead-zeppelin.png", "Break all 4 Zeppelin tethers", false),
        new(35, "De-Klawwed", "Silver", "de-klawwed.png", "Defeat Klaww", false),
        new(36, "Kerblamm!", "Silver", "kerblamm.png", "Destroy the Dark Eco crystals", false),
        new(37, "It's Cold Out Here", "Silver", "its-cold-out-here.png", "Stop all 3 glacier troops", false),
        new(38, "Battle Hardened", "Gold", "battle-hardened.png", "Defeat Gol and Maia", false),
        new(39, "Top of the Heap", "Platinum", "top-of-the-heap.png", "Earn the other 38 trophies", false),
    ];

    private static readonly Lazy<Trophy[]> Jak2Catalog = new(() => ReadCatalog(GameTitle.Jak2, 41));
    private static readonly Lazy<Trophy[]> Jak3Catalog = new(() => ReadCatalog(GameTitle.Jak3, 47));

    // Consume the native popup catalog, so names, tiers, art and saved IDs cannot drift.
    private static Trophy[] ReadCatalog(GameTitle game, int count)
    {
        var prefix = game.Id().ToUpperInvariant() + "_TROPHY(";
        using var file = typeof(TrophyStore).Assembly.GetManifestResourceStream($"{game.Id()}_trophies.inc")
            ?? throw new InvalidDataException($"The {game.Label()} trophy list is missing.");
        using var input = new StreamReader(file);
        var result = new List<Trophy>();
        while (input.ReadLine()?.Trim() is { } line)
        {
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.Split('"') is not [var header, var art, ", ", var title, ", ", var description, ")"]
                || !header.StartsWith(prefix, StringComparison.Ordinal)
                || header[prefix.Length..].Split(", ") is not [var number, var tier, ""]
                || !int.TryParse(number, out var id) || id != result.Count + 1
                || tier is not ("Bronze" or "Silver" or "Gold" or "Platinum") || Path.GetFileName(art) != art)
                throw new InvalidDataException($"The {game.Label()} trophy list is invalid.");
            result.Add(new(id, title, tier, art, description, false));
        }
        if (result.Count != count || result[^1].Tier != "Platinum")
            throw new InvalidDataException($"The {game.Label()} trophy list is incomplete.");
        return [.. result];
    }

    /// <summary>
    /// Returns every trophy in ID order. A path that doesn't exist yet means locked.
    /// Throws IOException if a link, a conflicting file or folder, or denied access makes the answer unreliable.
    /// </summary>
    public static IReadOnlyList<Trophy> Read(string profilePath, bool jak2 = false) =>
        Read(profilePath, jak2 ? GameTitle.Jak2 : GameTitle.Jak1);

    public static IReadOnlyList<Trophy> Read(string profilePath, GameTitle game)
    {
        // With a trailing separator Windows would inspect a link's target instead of the link.
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profilePath));
        var exists = Exists(folder, directory: true);
        foreach (var name in new[] { "OpenGOAL", game.Id(), "trophies" })
        {
            folder = Path.Combine(folder, name);
            exists = exists && Exists(folder, directory: true);
        }
        // The game treats the file's existence as the unlock, so its content doesn't matter.
        var catalog = game switch
        {
            GameTitle.Jak2 => Jak2Catalog.Value,
            GameTitle.Jak3 => Jak3Catalog.Value,
            _ => Catalog,
        };
        return Array.ConvertAll(catalog, trophy => trophy with
        {
            Earned = exists && Exists(Path.Combine(folder, $"{trophy.Id}.trophy"), directory: false),
        });
    }

    private static bool Exists(string path, bool directory)
    {
        FileAttributes attributes;
        try
        {
            // Unlike File.Exists, this tells a missing path from one that can't be read.
            attributes = File.GetAttributes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (UnauthorizedAccessException e)
        {
            throw new IOException($"Windows denied access to a trophy path: {path}", e);
        }
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.Offline)) != 0)
            throw new IOException($"Trophies require regular local files and folders. Check this path: {path}");
        if (attributes.HasFlag(FileAttributes.Directory) != directory)
            throw new IOException($"A {(directory ? "file" : "folder")} is blocking a trophy path. Move or rename it: {path}");
        return true;
    }
}
