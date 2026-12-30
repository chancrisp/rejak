namespace ReJak.Launcher;

public sealed record DebugCheckpoint(string Id, string Name);

public sealed record DebugLevel(string Name, DebugCheckpoint[] Spots);

/// <summary>
/// The campaign continue points in goal_src/jak1/engine/level/level-info.gc, in story order.
/// Title, intro, demo and test entries are left out on purpose.
/// </summary>
public static class DebugCheckpoints
{
    public static readonly IReadOnlyList<DebugLevel> Levels =
    [
        new("Geyser Rock",
        [
            new("training-start", "Start"),
            new("training-warp", "Warp gate"),
        ]),
        new("Sandover Village",
        [
            new("village1-hut", "Outside the sage's hut"),
            new("village1-warp", "Warp gate"),
        ]),
        new("Sentinel Beach", [new("beach-start", "Beach entrance")]),
        new("Forbidden Jungle",
        [
            new("jungle-start", "Jungle entrance"),
            new("jungle-tower", "Inside the temple"),
        ]),
        new("Misty Island",
        [
            new("misty-start", "Boat landing"),
            new("misty-silo", "Silo"),
            new("misty-silo2", "Silo far side"),
            new("misty-bike", "Zoomer"),
            new("misty-backside", "Back of the island"),
        ]),
        new("Fire Canyon",
        [
            new("firecanyon-start", "Canyon start"),
            new("firecanyon-end", "Canyon end"),
        ]),
        new("Rock Village",
        [
            new("village2-start", "Village entrance"),
            new("village2-warp", "Warp gate"),
            new("village2-dock", "Dock"),
        ]),
        new("Precursor Basin", [new("rolling-start", "Basin entrance")]),
        new("Lost Precursor City",
        [
            new("sunken-start", "City entrance"),
            new("sunken1", "Upper city first room"),
            new("sunken2", "Upper city second room"),
            new("sunken-tube1", "Tube"),
            new("sunkenb-start", "Exit chamber"),
            new("sunkenb-helix", "Helix chamber"),
        ]),
        new("Boggy Swamp",
        [
            new("swamp-start", "Swamp entrance"),
            new("swamp-dock1", "First dock"),
            new("swamp-cave1", "First cave"),
            new("swamp-dock2", "Second dock"),
            new("swamp-cave2", "Second cave"),
            new("swamp-cave3", "Third cave"),
            new("swamp-game", "Rat challenge"),
        ]),
        new("Mountain Pass",
        [
            new("ogre-start", "Pass entrance"),
            new("ogre-race", "Race start"),
            new("ogre-end", "Pass end"),
        ]),
        new("Volcanic Crater",
        [
            new("village3-start", "Crater entrance"),
            new("village3-warp", "Warp gate"),
            new("village3-farside", "Far side"),
        ]),
        new("Spider Cave",
        [
            new("maincave-start", "Cave entrance"),
            new("maincave-to-darkcave", "Path to dark cave"),
            new("darkcave-start", "Dark cave"),
            new("maincave-to-robocave", "Path to robot cave"),
            new("robocave-start", "Robot cave"),
            new("robocave-bottom", "Robot cave bottom"),
        ]),
        new("Snowy Mountain",
        [
            new("snow-start", "Mountain arrival"),
            new("snow-by-ice-lake", "Ice lake"),
            new("snow-by-ice-lake-alt", "Ice lake other side"),
            new("snow-flut-flut", "Flut Flut"),
            new("snow-across-from-flut", "Across from Flut Flut"),
            new("snow-pass-to-fort", "Pass to the fort"),
            new("snow-outside-cave", "Outside the cave"),
            new("snow-outside-fort", "Outside the fort"),
            new("snow-fort", "Inside the fort"),
        ]),
        new("Lava Tube",
        [
            new("lavatube-start", "Tube start"),
            new("lavatube-middle", "Middle"),
            new("lavatube-after-ribbon", "After the ribbon"),
            new("lavatube-end", "Tube end"),
        ]),
        new("Gol and Maia's Citadel",
        [
            new("citadel-warp", "Warp gate"),
            new("citadel-entrance", "Citadel entrance"),
            new("citadel-start", "Main chamber"),
            new("citadel-launch-start", "Launcher room start"),
            new("citadel-launch-end", "Launcher room end"),
            new("citadel-plat-start", "Platform room start"),
            new("citadel-plat-end", "Platform room end"),
            new("citadel-generator-start", "Generator room start"),
            new("citadel-generator-end", "Generator room end"),
            new("citadel-elevator", "Elevator"),
        ]),
        new("Final Boss",
        [
            new("finalboss-start", "Boss entrance"),
            new("finalboss-fight", "Boss fight"),
        ]),
        new("Sunspire Aqueduct",
        [
            new("sunspire-start", "Arrival overlook"),
            new("sunspire-east", "East landing"),
            new("sunspire-rest", "Lookout island"),
            new("sunspire-dial", "Sanctuary steps"),
            new("sunspire-high", "Upper aqueduct"),
            new("sunspire-head", "Western sluice"),
            new("sunspire-garden", "Waterfall garden"),
        ]),
    ];

    private static readonly HashSet<string> Ids =
        new(Levels.SelectMany(level => level.Spots).Select(spot => spot.Id), StringComparer.Ordinal);

    public static bool Contains(string? id) => id is not null && Ids.Contains(id);
}
