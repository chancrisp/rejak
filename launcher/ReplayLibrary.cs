using System.Globalization;
using System.IO;

namespace ReJak.Launcher;

internal sealed record ReplayChoice(string Id, int Task, string Name, string Scene, bool Boss);
internal sealed record ReplayChapter(string Title, string Scene, ReplayChoice[] Entries);

internal static class ReplayLibrary
{
    // Prefer an existing local capture. A download uses the matching level's
    // terrain instead, including chapters that have no collectible map.
    internal static string SceneRoom(GameTitle game, string scene) => (game, scene) switch
    {
        (GameTitle.Jak2, "fortress") => "prison",
        (GameTitle.Jak2, "palace") => "palcab",
        (GameTitle.Jak2, "slums") => "ctymarkb",
        (GameTitle.Jak2, "tomb") => "tomba",
        (GameTitle.Jak2, "haven") => "ctyport",
        (GameTitle.Jak3, "spargus") => "wascitya",
        (GameTitle.Jak3, "desert") => "desertb",
        (GameTitle.Jak3, "temple") => "templex",
        (GameTitle.Jak3, "return") => "ctyport",
        (GameTitle.Jak3, "battle") => "ctyindb",
        (GameTitle.Jak3, "artifacts") => "nstb",
        (GameTitle.Jak3, "factory") => "factoryb",
        (GameTitle.Jak3, "makers") => "stadium",
        _ => scene
    };

    internal static string SceneFile(string art, GameTitle game, string scene)
    {
        var photo = Path.Combine(art, "Replay", game.Id(), scene + ".png");
        if (File.Exists(photo)) return photo;
        var room = SceneRoom(game, scene);
        var map = Path.Combine(art, "Atlas", game.Id(), room + ".jpg");
        return File.Exists(map) ? map : Path.Combine(art, "Replay", game.Id(), room + ".jpg");
    }

    // Sections follow the original story order. Keep the numeric gaps in the
    // task IDs. The unused play-list entries are not playable missions.
    private static readonly (int Begin, string Title, string Scene)[] Haven =
    [
        (6, "Escape from the Fortress", "fortress"),
        (14, "Haven's Outskirts", "atoll"),
        (22, "The Baron's Palace", "palace"),
        (30, "The Underground", "forest"),
        (38, "The Seal of Mar", "slums"),
        (46, "Mar's Tomb", "tomb"),
        (55, "Haven City", "haven"),
        (63, "The Weapons Lab", "castle"),
        (70, "The Metal Head Nest", "nest")
    ];

    private static readonly (int Begin, string Title, string Scene)[] Spargus =
    [
        (10, "Spargus", "spargus"),
        (18, "The Wasteland", "desert"),
        (26, "The Monk Temple", "temple"),
        (34, "Return to Haven", "return"),
        (42, "The Battle for Haven", "battle"),
        (50, "The Artifacts", "artifacts"),
        (58, "The War Factory", "factory"),
        (66, "The Dark Makers", "makers")
    ];

    public static ReplayChapter[] Open(GameTitle title, AtlasArea[] areas, GameJournal journal)
    {
        ReplayChapter[] chapters;
        if (title == GameTitle.Jak1)
        {
            chapters = [.. areas.Where(a => a.Objectives.Length > 0).Select(Area),
                new("Final Boss", "finalboss", [new("112",112,"Defeat Gol and Maia","finalboss",true)])];
        }
        else
        {
            var groups = title == GameTitle.Jak2 ? Haven : Spargus;
            var playable = journal.Missions.Where(m => m.Checkpoint.Length > 0).OrderBy(m => m.Task).ToArray();
            if (playable.Length != (title == GameTitle.Jak2 ? 65 : 61) ||
                playable.Any(m => string.IsNullOrEmpty(m.Node) || !journal.Routes.ContainsKey(m.Checkpoint) ||
                    m.Id.Length > 63 || m.Id.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-'))))
                throw new InvalidDataException("The mission list and game checkpoints do not match.");
            chapters = groups.Select((g,i) =>
            {
                int end = i+1 < groups.Length ? groups[i+1].Begin : int.MaxValue;
                var choices = playable.Where(m => m.Task >= g.Begin && m.Task < end)
                    .Select(m => new ReplayChoice(m.Id, m.Task, m.Name, g.Scene,
                        m.Id is "palace-boss" or "tomb-boss" or "castle-boss" or "nest-boss"
                        or "mine-boss" or "factory-boss" or "desert-final-boss")).ToArray();
                return new ReplayChapter(g.Title, g.Scene, choices);
            }).ToArray();
        }
        var entries = chapters.SelectMany(c => c.Entries).ToArray();
        int expected = title switch
        {
            GameTitle.Jak1 => areas.Any(a => a.IsBonus) ? 105 : 102,
            GameTitle.Jak2 => 65,
            _ => 61
        };
        if (chapters.Any(c => c.Entries.Length is 0 or > 8) || entries.Length != expected ||
            entries.Select(m => m.Task).Distinct().Count() != expected ||
            entries.Select(m => m.Id).Distinct().Count() != expected)
            throw new InvalidDataException("Rebuild the local mission list for this edition.");
        return chapters;
    }

    internal static ReplayChapter Area(AtlasArea area)
    {
        // Identically named tethers and trades still have distinct objectives.
        var choices = area.Objectives.Select(o =>
        {
            var same = area.Objectives.Where(x => x.Name == o.Name).ToArray();
            var suffix = same.Length == 1 ? "" : $"  {Array.IndexOf(same,o)+1}/{same.Length}";
            return new ReplayChoice(o.Task.ToString(CultureInfo.InvariantCulture), o.Task,
                o.Name + suffix, area.Id, o.Task is 6 or 86);
        }).ToArray();
        return new(area.Title,area.Id,choices);
    }
}
