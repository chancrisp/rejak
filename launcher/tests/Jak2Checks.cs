using ReJak.Launcher;
using System.Buffers.Binary;

static void Expect(bool success, string what)
{
    if (!success) throw new InvalidOperationException(what);
}
static void Refuses<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

bool trophiesOnly = args is ["--trophies-only"];
if (args.Length == 1 && !trophiesOnly)
{
    var serial = DiscImage.Check(args[0], jak2: true);
    Refuses<SetupException>(() => DiscImage.Check(args[0]));
    Console.WriteLine($"Jak II disc recognized as {serial} and rejected by Jak 1.");
}

var root = Path.Combine(AppContext.BaseDirectory, "scratch", Guid.NewGuid().ToString("N"));
var installation = Installation.Checkout(root);
var store = new EditionStore(installation);
var profile = store.ProfilePath(Edition.Jak2);
var reimagined = store.ProfilePath(Edition.Jak2Reimagined);
var settingsFile = Path.Combine(profile, "OpenGOAL", "jak2", "settings", "pc-settings.gc");
string Seed(string relative, string contents = "fixture")
{
    var file = Path.GetFullPath(relative, root);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, contents);
    return file;
}
Directory.CreateDirectory(root);
if (trophiesOnly)
{
    CheckTrophies();
    return;
}
Expect(store.Read(Edition.Jak2) is { Fps: 120, Mouse: true, MouseCamera: true, InvertCameraX: false } &&
       !Directory.Exists(profile), "Reading a fresh Jak II profile must not write to it.");
Expect(reimagined == Path.Combine(root, ".rejak-jak2-reimagined") &&
       store.Read(Edition.Jak2Reimagined) == (store.Read(Edition.Jak2) with { Msaa = 4, Deadzone = .18f }) &&
       !Directory.Exists(reimagined),
       "Jak II Reimagined must start independently with modern controls.");
var other = Seed(".rejak-player/OpenGOAL/jak1/settings/pc-settings.gc", "preserve");
Refuses<FileNotFoundException>(() => store.Prepare(Edition.Jak2));
Refuses<FileNotFoundException>(() => store.Prepare(Edition.Jak2Reimagined));
Expect(!Directory.Exists(reimagined), "Missing game files must not create an empty profile.");
foreach (var program in installation.Programs)
    Seed("out/rejak-jak2/native/bin/" + Path.GetFileName(program).Replace("*", "1"));
foreach (var name in "KERNEL.CGO GAME.CGO TITLE.DGO INTROCST.DGO PRI.DGO CWI.DGO VAGDIR.AYB VAGWAD.ENG".Split(' '))
    Seed("out/jak2/iso/" + name);
foreach (var level in "GAME title introcst prison forexita ctywide".Split(' ')) Seed($"out/jak2/fr3/{level}.fr3");
Seed("game/graphics/opengl_renderer/shaders/collision.frag");
var play = store.Prepare(Edition.Jak2);
Expect(play.FileName == Path.Combine(root, "out", "rejak-jak2", "native", "bin", "ReJak.exe") &&
       play.ArgumentList.SequenceEqual(["--game", "jak2", "--proj-path", root, "--config-path", profile,
                                        "--", "-boot", "-fakeiso"]), "Incorrect play command.");
var text = File.ReadAllText(settingsFile);
var discord = Path.Combine(Path.GetDirectoryName(settingsFile)!, "rejak-discord.txt");
Expect(text.Contains("(discord-rpc? #t)") && File.Exists(discord), "New profiles show on Discord.");
File.WriteAllText(settingsFile, text.Replace("(discord-rpc? #t)", "(discord-rpc? #f)"));
_ = store.Prepare(Edition.Jak2);
Expect(File.ReadAllText(settingsFile).Contains("(discord-rpc? #f)"), "A player's Discord choice must survive.");
File.Delete(discord); // An older profile has no marker.
_ = store.Prepare(Edition.Jak2);
Expect(File.ReadAllText(settingsFile) == text && File.Exists(discord), "An older profile turns Discord on once.");
File.Delete(discord);
File.WriteAllText(settingsFile, text.Replace("(discord-rpc? #t)", "(discord-rpc? #f)"));
File.SetAttributes(settingsFile, FileAttributes.ReadOnly);
_ = store.Prepare(Edition.Jak2); // Read-only settings must not stop the game.
File.SetAttributes(settingsFile, FileAttributes.Normal);
File.WriteAllText(settingsFile, text);
Expect(text.StartsWith("(settings #x200000000") && text.Contains("(memcard-subtitles? #f)") &&
       !text.Contains("(subtitles? "), "Jak II settings format.");
var changed = store.Read(Edition.Jak2) with
{
    Fps = 90, Msaa = 4, MouseX = 19, MouseY = -12, Deadzone = .17f, CameraDistance = 2,
    Subtitles = true, SmoothMovement = true, Saturation = 75,
};
File.WriteAllText(settingsFile, text.Insert(text.LastIndexOf(')'), "(controller-swap-r1-r2? #t)\n  "));
store.Save(Edition.Jak2, changed);
Expect(store.Read(Edition.Jak2) == (changed with { SwapTriggers = true }), "Preserve game-owned keys.");
var controls = store.ReadControls(Edition.Jak2);
var fire = controls.Actions.Single(action => action.Name == "Fire weapon");
Expect(fire.Index == 9 && controls.Describe(fire, Device.Mouse) == "Button 4", "R1/R2 trigger swap.");
controls.Assign(fire, Device.Mouse, 1);
store.SaveControls(Edition.Jak2, controls);
Expect(store.ReadControls(Edition.Jak2).Describe(fire, Device.Mouse) == "Left click", "Mouse rebind roundtrip.");
var points = Jak2Checkpoints.Levels.SelectMany(level => level.Spots).ToArray();
Expect(points.Length == 115 && points.All(spot => Jak2Checkpoints.Contains(spot.Id)), "Missing Travel options.");
Refuses<ArgumentException>(() => store.PrepareJak2Debug("training-start"));
Refuses<ArgumentException>(() => store.PrepareJak2Debug("../prison-start"));
Refuses<ArgumentException>(() => store.PrepareDebug("prison-start"));
var debug = store.PrepareJak2Debug("prison-start");
Expect(debug.ArgumentList.SequenceEqual(["--game", "jak2", "--proj-path", root, "--config-path",
    store.Jak2DebugProfilePath, "--rejak-debug", "prison-start", "--", "-boot", "-debug", "-fakeiso"]),
    "Debug command must not target the campaign.");
var alternateDebug = store.PrepareJak2Debug("prison-start", reimagined: true);
Expect(alternateDebug.ArgumentList.SequenceEqual(["--jak2-reimagined", .. debug.ArgumentList]) &&
       !Directory.Exists(reimagined), "Reimagined debug must opt in without touching a campaign.");
Refuses<ArgumentException>(() => store.PrepareJak2Debug("../prison-start", reimagined: true));
Refuses<ArgumentException>(() => store.PrepareJak2Debug("prison-start", trial: true));
Refuses<ArgumentException>(() => store.PrepareJak2Debug("ctyport-start", reimagined: true, trial: true));
Expect(Jak2Checkpoints.TimeTrials.Spots.Select(spot => spot.Id).SequenceEqual(
    ["prison-start", "ctysluma-start"]), "Time trial destinations changed.");
foreach (var spot in Jak2Checkpoints.TimeTrials.Spots)
{
    var visit = store.PrepareJak2Debug(spot.Id, reimagined: true);
    var trial = store.PrepareJak2Debug(spot.Id, reimagined: true, trial: true);
    Expect(!visit.ArgumentList.Contains("--rejak-trial") && trial.ArgumentList.SequenceEqual(
        ["--jak2-reimagined", "--game", "jak2", "--proj-path", root, "--config-path",
         store.Jak2DebugProfilePath, "--rejak-debug", spot.Id, "--rejak-trial", "--", "-boot", "-debug", "-fakeiso"]),
        "A trial must use the isolated debug profile and an explicit course flag.");
}
Expect(!Directory.Exists(reimagined), "Time trials must not initialize a campaign.");
CheckTrialRecords(Path.Combine(root, "trial-reader"));
var alternate = store.Prepare(Edition.Jak2Reimagined);
Expect(alternate.FileName == play.FileName && alternate.ArgumentList.SequenceEqual(
    ["--jak2-reimagined", "--game", "jak2", "--proj-path", root, "--config-path", reimagined,
     "--", "-boot", "-fakeiso"]), "Reimagined campaign arguments.");
Expect(store.Read(Edition.Jak2Reimagined) is { Fps: 120, Msaa: 4, Deadzone: .18f, InvertCameraX: false, SwapTriggers: false },
       "Original settings leaked into Reimagined.");
var alternateSettings = store.Read(Edition.Jak2Reimagined) with { MouseX = 24, Subtitles = true };
store.Save(Edition.Jak2Reimagined, alternateSettings);
var alternateControls = store.ReadControls(Edition.Jak2Reimagined);
var alternateFire = alternateControls.Actions.Single(action => action.Name == "Fire weapon");
alternateControls.Assign(alternateFire, Device.Mouse, 3);
store.SaveControls(Edition.Jak2Reimagined, alternateControls);
Expect(store.Read(Edition.Jak2Reimagined) == alternateSettings &&
       store.ReadControls(Edition.Jak2Reimagined).Describe(alternateFire, Device.Mouse) == "Right click" &&
       store.ReadControls(Edition.Jak2).Describe(fire, Device.Mouse) == "Left click" &&
       store.Read(Edition.Jak2) == (changed with { SwapTriggers = true }) &&
       store.Prepare(Edition.Jak2).ArgumentList.SequenceEqual(play.ArgumentList),
       "Switching between Jak II editions changed the other profile.");
Expect(File.ReadAllText(other) == "preserve" && !Directory.Exists(store.DebugProfilePath) &&
       !Directory.Exists(store.ProfilePath(Edition.Reimagined)), "Cross-profile write.");
Console.WriteLine($"Settings, controls, play and debug profile isolation passed for {points.Length} checkpoints.");

Refuses<ArgumentException>(() => FaithfulBackups.CaptureJak2(store.Jak2DebugProfilePath));
Refuses<ArgumentException>(() => FaithfulBackups.CaptureJak2(store.ProfilePath(Edition.Faithful)));
Refuses<ArgumentException>(() => FaithfulBackups.Capture(profile));
Refuses<ArgumentException>(() => FaithfulBackups.CaptureJak2(reimagined));
Refuses<ArgumentException>(() => FaithfulBackups.CaptureJak2Reimagined(profile));
Refuses<ArgumentException>(() => FaithfulBackups.CaptureJak2Reimagined(store.Jak2DebugProfilePath));
Seed(Path.Combine(reimagined, "OpenGOAL", "jak2", "saves", "bank0.bin"), "alternate");
var copy = FaithfulBackups.CaptureJak2Reimagined(reimagined)!;
Expect(copy.StartsWith(Path.Combine(reimagined, "backups")) &&
       File.ReadAllText(Path.Combine(copy, "bank0.bin")) == "alternate" &&
       FaithfulBackups.CaptureJak2Reimagined(reimagined) is null && FaithfulBackups.CaptureJak2(profile) is null,
       "Reimagined backups must be independent.");
var bank = Seed(Path.Combine(profile, "OpenGOAL", "jak2", "saves", "bank0.bin"), "before");
var first = FaithfulBackups.CaptureJak2(profile)!;
Expect(FaithfulBackups.CaptureJak2(profile) is null, "Duplicate backup.");
File.WriteAllText(bank, "after");
var second = FaithfulBackups.CaptureJak2(profile)!;
Expect(first != second && File.ReadAllText(Path.Combine(first, "bank0.bin")) == "before" &&
       File.ReadAllText(Path.Combine(second, "bank0.bin")) == "after", "Backups must preserve both revisions.");
File.WriteAllText(settingsFile, "(settings #x1000A00040000)");
Refuses<InvalidDataException>(() => store.Save(Edition.Jak2, changed));
Expect(File.ReadAllText(settingsFile) == "(settings #x1000A00040000)", "Refuse foreign settings without changes.");
Console.WriteLine("Two save revisions, deduplication and wrong-profile protections passed.");

CheckTrophies();

static void CheckTrialRecords(string project)
{
    Directory.CreateDirectory(project);
    var trials = new EditionStore(project);
    var debug = trials.Jak2DebugProfilePath;
    var prison = Jak2Checkpoints.Courses.Single(course => course.Id == 1);
    var slums = Jak2Checkpoints.Courses.Single(course => course.Id == 2);
    Expect((prison.Gates, prison.Gold, prison.Silver, prison.Bronze) == (8, 1100, 1600, 2300) &&
           (slums.Gates, slums.Gold, slums.Silver, slums.Bronze) == (11, 1900, 2800, 4200), "Course targets.");
    var controls = trials.ReadTrialControls();
    var board = controls.Actions.Single(a => a.Name == "Jet-Board");
    Expect(prison.ReadBest(debug) is null && !Directory.Exists(debug), "Reading an empty trial profile wrote files.");
    controls.Assign(board, Device.Keyboard, 'v');
    var settings = Path.Combine(debug, "OpenGOAL", "jak2", "settings");
    Directory.CreateDirectory(settings);
    File.WriteAllText(Path.Combine(settings, "input-settings.json"), controls.ToJson());
    Expect(trials.ReadTrialControls().Describe(board, Device.Keyboard) == "V", "Jet-Board hint ignores debug bindings.");
    var folder = Path.Combine(debug, "OpenGOAL", "jak2", "trials");
    Directory.CreateDirectory(folder);
    foreach (var course in new[] { prison, slums })
    {
        var file = Path.Combine(folder, course.Start.Id + ".rjt");
        Expect(course.ReadBest(debug) is null, "Cross-course best.");
        int ticks = course.Gold * 3 + 1;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RJT1"u8);
        writer.Write(course.Id);
        writer.Write(ticks);
        writer.Write(course.Gates);
        writer.Write(2);
        for (int i = 1; i <= course.Gates; i++) writer.Write(ticks * i / course.Gates);
        foreach (int tick in new[] { 0, ticks })
        {
            writer.Write(tick);
            writer.Write(course.Spawn.X);
            writer.Write(course.Spawn.Y);
            writer.Write(course.Spawn.Z);
        }
        var valid = stream.ToArray();
        File.WriteAllBytes(file, valid);
        Expect(course.ReadBest(debug) == course.Gold + 1 && File.ReadAllBytes(file).SequenceEqual(valid),
               "Time must round up exactly as in the game without editing the best.");
        Expect(course.Medal(course.Gold) == "Gold" && course.Medal(course.Gold + 1) == "Silver" &&
               course.Medal(course.Silver) == "Silver" && course.Medal(course.Silver + 1) == "Bronze" &&
               course.Medal(course.Bronze) == "Bronze" && course.Medal(course.Bronze + 1) is null, "Medal boundaries.");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Expect(course.ReadBest(debug) is null, "Locked record should be ignored.");
        int samples = 20 + course.Gates * 4;
        foreach (var (offset, value) in new[] { (0, 0), (4, 3 - course.Id), (8, 0), (8, 1_080_001), (12, 9),
            (16, 1), (16, int.MaxValue), (24, 0), (samples - 4, ticks - 1), (samples, 1), (samples + 4, 0),
            (samples + 16, ticks - 1), (samples + 20, BitConverter.SingleToInt32Bits(float.NaN)) })
        {
            var broken = valid.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(broken.AsSpan(offset), value);
            File.WriteAllBytes(file, broken);
            Expect(course.ReadBest(debug) is null, $"Invalid record word accepted at {offset}.");
        }
        File.WriteAllBytes(file, valid[..^1]);
        Expect(course.ReadBest(debug) is null, "Truncated trial record.");
        File.WriteAllBytes(file, [.. valid, 0]);
        Expect(course.ReadBest(debug) is null, "Trailing trial data.");
    }
    Expect(Jak2Trial.Time(1101) == "0:11.01" && Jak2Trial.Time(6023) == "1:00.23", "Time display.");
    Console.WriteLine("Trial controls, gate targets, personal bests, medal boundaries and damaged records passed.");
}

void CheckTrophies()
{
    Seed(Path.Combine(profile, "OpenGOAL", "jak1", "trophies", "4.trophy"));
    Seed(Path.Combine(profile, "OpenGOAL", "jak2", "trophies", "1.trophy"));
    Seed(Path.Combine(profile, "OpenGOAL", "jak2", "trophies", "41.trophy"));
    var trophies = TrophyStore.Read(profile, jak2: true);
    Expect(trophies.Count == 41 && trophies.Count(t => t.Tier == "Bronze") == 26
           && trophies.Count(t => t.Tier == "Silver") == 10 && trophies.Count(t => t.Tier == "Gold") == 4
           && trophies[^1].Tier == "Platinum", "Jak II trophy tiers.");
    Expect(trophies.Where(t => t.Earned).Select(t => t.Id).SequenceEqual([1, 41]), "Cross-game trophy unlock.");
    Seed(Path.Combine(reimagined, "OpenGOAL", "jak2", "trophies", "2.trophy"));
    Expect(TrophyStore.Read(reimagined, GameTitle.Jak2).Where(t => t.Earned).Select(t => t.Id).SequenceEqual([2])
           && TrophyStore.Read(profile, GameTitle.Jak2).Where(t => t.Earned).Select(t => t.Id).SequenceEqual([1, 41]),
           "Cross-edition trophy unlock.");
    Console.WriteLine("Trophy IDs, tiers and separate Jak II markers passed.");
}
