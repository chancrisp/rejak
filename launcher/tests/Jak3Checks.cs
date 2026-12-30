using System.Buffers.Binary;
using System.IO;
using System.Text;
using ReJak.Launcher;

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

foreach (var (boot, serial) in new[] {
    ("SCUS_973.30","SCUS-97330"), ("SCUS_975.16","SCUS-97516"),
    ("SCES_524.60","SCES-52460"), ("SCKA_200.40","SCKA-20040") })
{
    Expect(DiscImage.Check(new MemoryStream(Disc(boot)), GameTitle.Jak3) == serial, "Jak 3 serial.");
    Refuses<SetupException>(() => DiscImage.Check(new MemoryStream(Disc(boot)), GameTitle.Jak2));
}
Refuses<SetupException>(() => DiscImage.Check(new MemoryStream(Disc("SCUS_973.30")[..^2048]), GameTitle.Jak3));
Refuses<SetupException>(() => DiscImage.Check(new MemoryStream(Disc("SCUS_971.24")), GameTitle.Jak3));
Refuses<SetupException>(() => DiscImage.Check(new MemoryStream(Disc("SCUS_972.65")), GameTitle.Jak3));
if (args.Length == 1)
{
    // Optional read-only test against an actual Jak II disc.
    Expect(DiscImage.Check(args[0], GameTitle.Jak2).Length > 0, "Expected a Jak II ISO.");
    Refuses<SetupException>(() => DiscImage.Check(args[0], GameTitle.Jak3));
    Console.WriteLine("Jak II ISO rejected by Jak 3.");
}
Console.WriteLine("Jak 3 serial detection and incomplete disc rejection passed.");

var root = Path.Combine(AppContext.BaseDirectory, "scratch", Guid.NewGuid().ToString("N"));
var installation = Installation.Checkout(root);
var store = new EditionStore(installation);
var profile = store.ProfilePath(Edition.Jak3);
var settingsFile = Path.Combine(profile, "OpenGOAL", "jak3", "settings", "pc-settings.gc");
string Seed(string relative, string contents = "fixture")
{
    var file = Path.GetFullPath(relative, root);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, contents);
    return file;
}
Directory.CreateDirectory(root);
var setup = new GameSetup(installation, GameTitle.Jak3);
Seed("goal_src/jak3/game.gp");
Seed("out/rejak-jak3/bin/extractor.exe");
Seed("out/rejak-jak2/disc/jak2/buildinfo.json");
Expect(setup.Need() == SetupNeed.Disc, "Jak II data cannot complete Jak 3 setup.");
var disc = Seed("out/rejak-jak3/disc/jak3/buildinfo.json");
Expect(setup.Need() == SetupNeed.Disc, "An incomplete copy is not a rebuild source.");
Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(disc)!, "DGO"));
Expect(setup.Need() == SetupNeed.Rebuild, "Retry from the validated disc when game files are absent.");
using (File.Open(Path.Combine(root, "out/rejak-jak3/import.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
{
    try
    {
        setup.Run(null, (_, _) => { }, CancellationToken.None).GetAwaiter().GetResult();
        throw new InvalidOperationException("Concurrent Jak 3 setup was allowed.");
    }
    catch (SetupException problem) when (problem.Problem == "Jak 3 setup is busy") { }
}
Expect(File.ReadAllText(disc) == "fixture", "Setup changed the saved disc.");
Console.WriteLine("Disc retry and concurrent setup protection passed.");
Expect(store.Read(Edition.Jak3) is { Fps: 120, Mouse: true, MouseCamera: true, InvertCameraX: false } &&
       !Directory.Exists(profile), "Reading a fresh Jak 3 profile must not write to it.");
var other = Seed(".rejak-player/OpenGOAL/jak1/settings/pc-settings.gc", "preserve");
Refuses<FileNotFoundException>(() => store.Prepare(Edition.Jak3));
foreach (var program in installation.Programs)
    Seed("out/rejak-jak3/native/bin/" + Path.GetFileName(program).Replace("*", "1"));
foreach (var name in "KERNEL.CGO GAME.CGO TITLE.DGO INTROCST.DGO WIN.DGO WCA.DGO VAGDIR.AYB VAGWAD.ENG 0COMMON.TXT".Split(' '))
    Seed("out/jak3/iso/" + name);
foreach (var level in "GAME title wasintro wascitya".Split(' ')) Seed($"out/jak3/fr3/{level}.fr3");
Seed("game/graphics/opengl_renderer/shaders/collision.frag");
Expect(!EditionStore.HasGameData(root, GameTitle.Jak3), "Missing international audio bank was accepted.");
Seed("out/jak3/iso/VAGWAD.INT");
Expect(setup.Need() == SetupNeed.Nothing, "Standalone builds should skip setup.");
Seed(installation.Jak3BuildState, "building");
Expect(setup.Need() == SetupNeed.Rebuild, "An interrupted build with startup files must still be retried.");
Refuses<IOException>(() => store.Prepare(Edition.Jak3));
Refuses<IOException>(() => store.PrepareJak3Debug("wascity-start"));
Expect(!Directory.Exists(profile) && !Directory.Exists(store.Jak3DebugProfilePath), "Partial builds cannot touch profiles.");
Seed(installation.Jak3BuildState, "complete");
Expect(setup.Need() == SetupNeed.Nothing, "Completed game should skip setup.");
Console.WriteLine("Interrupted late build blocks Play and Debug until complete.");
var play = store.Prepare(Edition.Jak3);
Expect(play.FileName == Path.Combine(root, "out", "rejak-jak3", "native", "bin", "ReJak.exe") &&
       play.ArgumentList.SequenceEqual(["--game", "jak3", "--proj-path", root, "--config-path", profile,
                                        "--", "-boot", "-fakeiso"]), "Incorrect play command.");
var text = File.ReadAllText(settingsFile);
var discord = Path.Combine(Path.GetDirectoryName(settingsFile)!, "rejak-discord.txt");
Expect(text.Contains("(discord-rpc? #t)") && File.Exists(discord), "New profiles show on Discord.");
File.WriteAllText(settingsFile, text.Replace("(discord-rpc? #t)", "(discord-rpc? #f)"));
_ = store.Prepare(Edition.Jak3);
Expect(File.ReadAllText(settingsFile).Contains("(discord-rpc? #f)"), "A player's Discord choice must survive.");
File.Delete(discord); // An older profile has no marker.
_ = store.Prepare(Edition.Jak3);
Expect(File.ReadAllText(settingsFile) == text && File.Exists(discord), "An older profile turns Discord on once.");
File.Delete(discord);
File.WriteAllText(settingsFile, text.Replace("(discord-rpc? #t)", "(discord-rpc? #f)"));
File.SetAttributes(settingsFile, FileAttributes.ReadOnly);
_ = store.Prepare(Edition.Jak3); // Read-only settings must not stop the game.
File.SetAttributes(settingsFile, FileAttributes.Normal);
File.WriteAllText(settingsFile, text);
Expect(text.StartsWith("(settings #x300000000") && text.Contains("(fps 120)") && text.Contains("(vsync #f)") && text.Contains("(memcard-subtitles? #f)") &&
       !text.Contains("(subtitles? "), "Jak 3 settings format.");
var defaults = store.ReadControls(Edition.Jak3);
string? Binding(string action, Device device) =>
    defaults.Describe(defaults.Actions.Single(a => a.Name == action), device);
Expect(Binding("Fire weapon",Device.Mouse) == "Left click" &&
       Binding("Spin",Device.Mouse) == "Right click" &&
       Binding("Jump / Confirm",Device.Keyboard) == "Space" &&
       Binding("Look / Debug menu",Device.Keyboard) == "Period" &&
       Binding("Dark / Light Jak",Device.Keyboard) == "1", "Jak 3 default bindings.");
var changed = store.Read(Edition.Jak3) with
{
    Fps = 90, Msaa = 4, MouseX = 19, MouseY = -12, Deadzone = .17f, CameraDistance = 2,
    Subtitles = true, SmoothMovement = true, Saturation = 75,
};
File.WriteAllText(settingsFile, text.Insert(text.LastIndexOf(')'), "(controller-swap-r1-r2? #t)\n  "));
store.Save(Edition.Jak3, changed);
Expect(store.Read(Edition.Jak3) == (changed with { SwapTriggers = true }), "Preserve game-owned keys.");
var controls = store.ReadControls(Edition.Jak3);
var fire = controls.Actions.Single(action => action.Name == "Fire weapon");
Expect(fire.Index == 9 && controls.Describe(fire, Device.Mouse) == "Button 4", "R1/R2 trigger swap.");
controls.Assign(fire, Device.Mouse, 1);
store.SaveControls(Edition.Jak3, controls);
Expect(store.ReadControls(Edition.Jak3).Describe(fire, Device.Mouse) == "Left click", "Mouse rebind roundtrip.");
var points = Jak3Checkpoints.Levels.SelectMany(level => level.Spots).ToArray();
Expect(points.Length == 183 && Jak3Checkpoints.Levels.Count == 24 && points.All(spot => Jak3Checkpoints.Contains(spot.Id)), "Missing Travel options.");
using (var reader = new StreamReader(typeof(Jak3Checkpoints).Assembly.GetManifestResourceStream("jak3-level-info.gc")!))
{
    var info = reader.ReadToEnd();
    foreach (var spot in points)
    {
        var marker = $":name \"{spot.Id}\"";
        int at = info.IndexOf(marker, StringComparison.Ordinal);
        Expect(at >= 0 && at == info.LastIndexOf(marker, StringComparison.Ordinal) && spot.Id.Length <= 63,
            $"Missing or ambiguous checkpoint {spot.Id}");
    }

    // A cold launch has no previous room loaded. These children require their
    // master even when the child is only preloaded, before it becomes visible.
    void ExpectMasterFirst(string checkpoint, string master, params string[] children)
    {
        int start = info.IndexOf($":name \"{checkpoint}\"", StringComparison.Ordinal);
        int end = info.IndexOf(":want-sound", start, StringComparison.Ordinal);
        var request = info[start..end];
        int parent = request.IndexOf($":name '{master} ", StringComparison.Ordinal);
        foreach (var child in children)
            Expect(parent >= 0 && parent < request.IndexOf($":name '{child} ", StringComparison.Ordinal),
                $"{checkpoint} must load {master} before {child}.");
    }
    ExpectMasterFirst("templea-hover-test", "templea", "templeb", "templec");
    ExpectMasterFirst("forestb-start", "foresta", "forestb");
}
Refuses<ArgumentException>(() => store.PrepareJak3Debug("prison-start"));
Refuses<ArgumentException>(() => store.PrepareJak3Debug("training-start"));
Refuses<ArgumentException>(() => store.PrepareJak3Debug("../wascity-start"));
Refuses<ArgumentException>(() => store.PrepareDebug("wascity-start"));
var debug = store.PrepareJak3Debug("wascity-start");
Expect(debug.ArgumentList.SequenceEqual(["--game", "jak3", "--proj-path", root, "--config-path",
    store.Jak3DebugProfilePath, "--rejak-debug", "wascity-start", "--", "-boot", "-debug", "-fakeiso"]),
    "Debug command must not target the campaign.");
Expect(File.ReadAllText(other) == "preserve" && !Directory.Exists(store.DebugProfilePath) &&
       !Directory.Exists(store.ProfilePath(Edition.Reimagined)), "Cross-profile write.");
Console.WriteLine($"Settings, controls, play and debug profile isolation passed for {points.Length} checkpoints.");

Refuses<ArgumentException>(() => FaithfulBackups.CaptureJak3(store.Jak3DebugProfilePath));
Refuses<ArgumentException>(() => FaithfulBackups.CaptureJak3(store.ProfilePath(Edition.Faithful)));
Refuses<ArgumentException>(() => FaithfulBackups.Capture(profile));
var bank = Seed(Path.Combine(profile, "OpenGOAL", "jak3", "saves", "bank0.bin"), "before");
var first = FaithfulBackups.CaptureJak3(profile)!;
Expect(FaithfulBackups.CaptureJak3(profile) is null, "Duplicate backup.");
File.WriteAllText(bank, "after");
var second = FaithfulBackups.CaptureJak3(profile)!;
Expect(first != second && File.ReadAllText(Path.Combine(first, "bank0.bin")) == "before" &&
       File.ReadAllText(Path.Combine(second, "bank0.bin")) == "after", "Backups must preserve both revisions.");
File.WriteAllText(settingsFile, "(settings #x1000A00040000)");
Refuses<InvalidDataException>(() => store.Save(Edition.Jak3, changed));
Expect(File.ReadAllText(settingsFile) == "(settings #x1000A00040000)", "Refuse foreign settings without changes.");
Console.WriteLine("Two save revisions, deduplication and wrong-profile protections passed.");

CheckTrophies();
void CheckTrophies()
{
    Seed(Path.Combine(profile, "OpenGOAL", "jak2", "trophies", "7.trophy"));
    Seed(Path.Combine(profile, "OpenGOAL", "jak1", "trophies", "4.trophy"));
    Seed(Path.Combine(profile, "OpenGOAL", "jak3", "trophies", "1.trophy"));
    Seed(Path.Combine(profile, "OpenGOAL", "jak3", "trophies", "47.trophy"));
    var trophies = TrophyStore.Read(profile, GameTitle.Jak3);
    Expect(trophies.Count == 47 && trophies.Count(t => t.Tier == "Bronze") == 34
           && trophies.Count(t => t.Tier == "Silver") == 9 && trophies.Count(t => t.Tier == "Gold") == 3
           && trophies[^1].Tier == "Platinum", "Jak 3 trophy tiers.");
    Expect(trophies.Where(t => t.Earned).Select(t => t.Id).SequenceEqual([1, 47]), "Cross-game trophy unlock.");
    Console.WriteLine("Trophy IDs, tiers and separate Jak 3 markers passed.");
}

// A minimal in-memory ISO directory for testing disc identification only.
static byte[] Disc(string? boot)
{
    const int sector = 2048;
    var disc = new byte[26 * sector];
    var volume = disc.AsSpan(16 * sector);
    volume[0] = 1;
    "CD001"u8.CopyTo(volume[1..]);
    Entry(volume[156..], "\0", 20, sector, folder: true);
    var root = disc.AsSpan(20 * sector);
    int at = 0;
    at += Entry(root[at..], "\0", 20, sector, folder: true);
    at += Entry(root[at..], "\u0001", 20, sector, folder: true);
    at += Entry(root[at..], "DGO", 22, sector, folder: true);
    if (boot != null)
    {
        var text = Encoding.ASCII.GetBytes($"BOOT2 = cdrom0:\\{boot};1\r\nVER = 1.00\r\nVMODE = NTSC\r\n");
        text.CopyTo(disc.AsSpan(21 * sector));
        at += Entry(root[at..], "SYSTEM.CNF;1", 21, text.Length, folder: false);
    }
    var levels = disc.AsSpan(22 * sector);
    at = Entry(levels, "\0", 22, sector, folder: true);
    at += Entry(levels[at..], "\u0001", 20, sector, folder: true);
    Entry(levels[at..], "GAME.CGO;1", 23, 3 * sector, folder: false);
    return disc;

    static int Entry(Span<byte> to, string name, uint start, int length, bool folder)
    {
        int size = 33 + name.Length + (name.Length + 1) % 2;
        to[0] = (byte)size;
        BinaryPrimitives.WriteUInt32LittleEndian(to[2..], start);
        BinaryPrimitives.WriteUInt32LittleEndian(to[10..], (uint)length);
        to[25] = (byte)(folder ? 2 : 0);
        to[32] = (byte)name.Length;
        Encoding.ASCII.GetBytes(name).CopyTo(to[33..]);
        return size;
    }
}
