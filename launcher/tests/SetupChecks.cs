using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReJak.Launcher;

// Checks for the first-run setup: finding the layout, reading disc images, following the importer
// and making the lettering and sounds. Uses made-up discs and a stand-in importer in its own folder.
// The last two checks also compare against this checkout's real files when they exist.

if (args.Contains("--proj-path")) return FakeImporter.Run(args);

var run = Path.Combine(FindCheckout(), "out", "setup-checks", $"{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}");
Directory.CreateDirectory(run);
int passed = 0, failed = 0;

await Check("Finds a download and keeps its saves in AppData", () =>
{
    var home = NewDownload("find", "build-a");
    var found = WithAppData(Path.Combine(run, "roaming"), () => Installation.Find(Path.Combine(home, "launcher")))!;
    Same(Path.Combine(home, "data"), found.Project);
    Same(Path.Combine(home, "ReJak.exe"), found.Game);
    Same("build-a", found.Build);
    True(found.IsDownload);
    var store = new EditionStore(found);
    Same(Path.Combine(run, "roaming", "ReJak", ".rejak-player"), store.ProfilePath(Edition.Faithful));
    Same(Path.Combine(run, "roaming", "ReJak", ".rejak-reimagined"), store.ProfilePath(Edition.Reimagined));
    // The game only accepts a Debug Mode profile inside its project folder.
    Same(Path.Combine(home, "data", ".rejak-debug"), store.DebugProfilePath);
    False(Directory.Exists(Path.Combine(run, "roaming")));
    return Task.CompletedTask;
});

await Check("Finds a checkout and leaves its layout alone", () =>
{
    var root = Folder("checkout");
    File.WriteAllText(Path.Combine(root, "CMakeLists.txt"), "");
    var found = Installation.Find(Path.Combine(root, "out", "launcher"))!;
    Same(root, found.Project);
    Same(Path.Combine(root, "out", "build", "Release", "bin", "ReJak.exe"), found.Game);
    Same(Path.Combine(root, ".rejak-player"), new EditionStore(found).ProfilePath(Edition.Faithful));
    False(found.IsDownload);
    Same(null, Installation.Find(Path.Combine(Folder("neither"), "a", "b")));
    // Without the importer a checkout goes straight to its usual menu.
    Same(SetupNeed.Nothing, new GameSetup(found).Need());
    return Task.CompletedTask;
});

await Check("Accepts the four Jak 1 releases", () =>
{
    foreach (var (boot, serial) in new[] { ("SCUS_971.24", "SCUS-97124"), ("SCES_503.61", "SCES-50361"), ("SCPS_150.21", "SCPS-15021"), ("scps_560.03", "SCPS-56003") })
        Same(serial, DiscImage.Check(new MemoryStream(Disc(boot))));
    return Task.CompletedTask;
});

await Check("Explains the wrong disc", () =>
{
    Problem("That's Jak II", () => DiscImage.Check(new MemoryStream(Disc("SCUS_972.65"))));
    Problem("That's Jak 3", () => DiscImage.Check(new MemoryStream(Disc("SCES_524.60"))));
    Problem("That's Jak X", () => DiscImage.Check(new MemoryStream(Disc("SCUS_974.29"))));
    Problem("That's a different PS2 game", () => DiscImage.Check(new MemoryStream(Disc("SLUS_200.02"))));
    Problem("That isn't a PS2 disc image", () => DiscImage.Check(new MemoryStream(Disc(null))));
    Problem("That isn't a PS2 disc image", () => DiscImage.Check(new MemoryStream()));
    Problem("That isn't a PS2 disc image", () => DiscImage.Check(new MemoryStream(new byte[100_000])));
    Problem("That isn't a PS2 disc image", () => DiscImage.Check(new MemoryStream(Encoding.ASCII.GetBytes(new string('x', 60_000)))));
    return Task.CompletedTask;
});

await Check("Notices a cut-off or damaged image", () =>
{
    var disc = Disc("SCUS_971.24");
    Problem("This ISO is incomplete", () => DiscImage.Check(new MemoryStream(disc[..^2048])));
    Problem("This ISO is incomplete", () => DiscImage.Check(new MemoryStream(disc[..(21 * 2048)])));
    // A folder that contains itself must not loop forever.
    var loop = Disc("SCUS_971.24");
    BinaryPrimitives.WriteUInt32LittleEndian(loop.AsSpan(IndexOfEntry(loop, "DGO") + 2), 20);
    Problem("That isn't a PS2 disc image", () => DiscImage.Check(new MemoryStream(loop)));
    // Random damage may be accepted or refused, but only ever with a setup message.
    var random = new Random(3);
    for (int i = 0; i < 3000; i++)
    {
        var damaged = (byte[])disc.Clone();
        for (int k = 0; k < 6; k++) damaged[random.Next(16 * 2048, damaged.Length)] = (byte)random.Next(256);
        try { DiscImage.Check(new MemoryStream(damaged)); }
        catch (SetupException) { }
    }
    return Task.CompletedTask;
});

await Check("Never changes the disc image and copes with a locked one", () =>
{
    var iso = Path.Combine(Folder("locked"), "disc.iso");
    File.WriteAllBytes(iso, Disc("SCUS_971.24"));
    File.SetAttributes(iso, FileAttributes.ReadOnly);
    Same("SCUS-97124", DiscImage.Check(iso));
    File.SetAttributes(iso, FileAttributes.Normal);
    using (new FileStream(iso, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Problem("Windows couldn't open that file", () => DiscImage.Check(iso));
    Problem("Windows couldn't open that file", () => DiscImage.Check(iso + ".missing"));
    return Task.CompletedTask;
});

await Check("Follows a real importer log without going backwards", () =>
{
    var progress = new ImportProgress(1000);
    double last = 0;
    var stages = new List<SetupStage>();
    foreach (var line in FakeImporter.Output(withDisc: true, bytes: 1000))
    {
        progress.Read(line);
        True(progress.Fraction >= last && progress.Fraction <= 1);
        last = progress.Fraction;
        if (stages.LastOrDefault((SetupStage)(-1)) != progress.Stage) stages.Add(progress.Stage);
    }
    Same("Disc,Levels,Game", string.Join(',', stages));
    True(progress.Finished);
    True(last > .97);
    // Messages that only look similar must not move the bar.
    var quiet = new ImportProgress(1000);
    foreach (var line in new[] { "", "100% done", "[abc%] x", "Processing Link Data...", "Extracting", "Successfully built" })
        False(quiet.Read(line));
    False(quiet.Finished);
    return Task.CompletedTask;
});

await Check("Imports a disc, then never asks again", async () =>
{
    var (home, setup, iso) = NewSetup("import", "ok");
    Same(SetupNeed.Disc, setup.Need());
    var seen = new List<(SetupStage Stage, double Fraction)>();
    await setup.Run(iso, (stage, fraction) => { lock (seen) seen.Add((stage, fraction)); }, default);
    Same(SetupNeed.Nothing, setup.Need());
    Same(SetupNeed.Nothing, NewSetupIn(home).Need());
    Same(1.0, seen[^1].Fraction);
    for (int i = 1; i < seen.Count; i++) True(seen[i].Fraction >= seen[i - 1].Fraction);
    var arguments = File.ReadAllLines(Path.Combine(home, "data", "arguments.txt"));
    Same(iso, arguments[0]);
    foreach (var expected in new[] { "--extract", "--validate", "--decompile", "--compile", "--disable-ansi" }) True(arguments.Contains(expected));
    Same(Path.Combine(home, "data"), arguments[Array.IndexOf(arguments, "--proj-path") + 1]);
    False(Directory.Exists(Path.Combine(home, "data", "iso_data", "_temp")));
    Same(0, Directory.GetFiles(Path.Combine(home, "data"), ".rejak-*").Length);
});

await Check("Rebuilds after an update without the disc image", async () =>
{
    var (home, setup, iso) = NewSetup("update", "ok");
    await setup.Run(iso, (_, _) => { }, default);
    var data = Path.Combine(home, "data");
    var old = Path.Combine(data, "out", "jak1", "obj", "left-over.o");
    Directory.CreateDirectory(Path.GetDirectoryName(old)!);
    File.WriteAllText(old, "old build");
    var other = Path.Combine(data, "out", "jak1", "notes.txt");
    File.WriteAllText(other, "keep");
    File.WriteAllText(Path.Combine(data, Installation.BuildFile), "build-b\r\n");

    setup = NewSetupIn(home);
    Same(SetupNeed.Rebuild, setup.Need());
    await setup.Run(null, (_, _) => { }, default);
    Same(SetupNeed.Nothing, setup.Need());
    False(File.Exists(old));
    True(File.Exists(other));
    var arguments = File.ReadAllLines(Path.Combine(data, "arguments.txt"));
    Same(Path.Combine(data, "iso_data", "jak1"), arguments[0]);
    False(arguments.Contains("--extract"));
});

await Check("Explains what the importer refused", async () =>
{
    foreach (var (code, problem) in new[]
             {
                 (4001, "That isn't a Jak 1 disc"), (4012, "ReJak doesn't recognize this copy"), (4041, "This ISO is incomplete"),
                 (4030, "Setup couldn't finish"), (-1073740791, "Setup couldn't finish"),
             })
    {
        var (home, setup, iso) = NewSetup($"refused{code}", $"exit {code}");
        await ProblemAsync(problem, () => setup.Run(iso, (_, _) => { }, default));
        Same(SetupNeed.Disc, setup.Need());
        False(Directory.Exists(Path.Combine(home, "data", "iso_data", "_temp")));
    }
});

await Check("Doesn't trust a build that failed quietly", async () =>
{
    // The real importer exits with 0 when its last step fails.
    var (_, setup, iso) = NewSetup("quiet", "quiet");
    await ProblemAsync("Setup couldn't finish", () => setup.Run(iso, (_, _) => { }, default));
    Same(SetupNeed.Rebuild, setup.Need());
    var (_, missing, iso2) = NewSetup("missing", "missing");
    await ProblemAsync("Setup couldn't finish", () => missing.Run(iso2, (_, _) => { }, default));
    Same(SetupNeed.Rebuild, missing.Need());
});

await Check("Stops when cancelled and cleans up after itself", async () =>
{
    var (home, setup, iso) = NewSetup("cancel", "slow");
    using var cancel = new CancellationTokenSource();
    var work = setup.Run(iso, (_, fraction) => { if (fraction > .05) cancel.Cancel(); }, cancel.Token);
    var clock = Stopwatch.StartNew();
    try
    {
        await work;
        throw new Exception("The cancelled import finished.");
    }
    catch (OperationCanceledException) { }
    True(clock.Elapsed < TimeSpan.FromSeconds(12));
    var id = int.Parse(File.ReadAllText(Path.Combine(home, "data", "process.txt")));
    True(HasExited(id));
    False(Directory.Exists(Path.Combine(home, "data", "iso_data", "_temp")));
    Same(SetupNeed.Disc, setup.Need());
});

await Check("An interrupted rebuild is never taken for a finished one", async () =>
{
    var (home, setup, iso) = NewSetup("interrupted", "ok");
    await setup.Run(iso, (_, _) => { }, default);
    File.WriteAllText(Path.Combine(home, "data", "importer.txt"), "slow");
    using var cancel = new CancellationTokenSource();
    try { await setup.Run(null, (_, fraction) => { if (fraction > .3) cancel.Cancel(); }, cancel.Token); }
    catch (OperationCanceledException) { }
    Same(SetupNeed.Rebuild, NewSetupIn(home).Need());
});

await Check("Leaves saves, the disc image and linked folders alone", async () =>
{
    var (home, setup, iso) = NewSetup("safe", "ok");
    var data = Path.Combine(home, "data");
    var save = Path.Combine(run, "safe-profiles", ".rejak-player", "OpenGOAL", "jak1", "saves", "bank0.bin");
    Directory.CreateDirectory(Path.GetDirectoryName(save)!);
    File.WriteAllText(save, "progress");
    // A link in place of a build folder must not lead the clean-up somewhere else.
    var outside = Folder("outside");
    File.WriteAllText(Path.Combine(outside, "important.txt"), "keep");
    Directory.CreateDirectory(Path.Combine(data, "out", "jak1"));
    Link(Path.Combine(data, "out", "jak1", "obj"), outside);
    var before = File.ReadAllBytes(iso);
    await setup.Run(iso, (_, _) => { }, default);
    Same("keep", File.ReadAllText(Path.Combine(outside, "important.txt")));
    Same("progress", File.ReadAllText(save));
    True(before.AsSpan().SequenceEqual(File.ReadAllBytes(iso)));

    // Windows refuses to remove a folder with a link inside it. That may stop setup, but never empties the link.
    Directory.CreateDirectory(Path.Combine(data, "out", "jak1", "fr3"));
    Link(Path.Combine(data, "out", "jak1", "fr3", "inner"), outside);
    try { await setup.Run(iso, (_, _) => { }, default); }
    catch (UnauthorizedAccessException) { }
    Same("keep", File.ReadAllText(Path.Combine(outside, "important.txt")));
});

await Check("Says when Windows protects the folder", async () =>
{
    var (home, setup, iso) = NewSetup("protected", "ok");
    var data = new DirectoryInfo(Path.Combine(home, "data"));
    var deny = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.CreateFiles,
        AccessControlType.Deny);
    var access = data.GetAccessControl();
    access.AddAccessRule(deny);
    data.SetAccessControl(access);
    try { await ProblemAsync("ReJak can't save files in this folder", () => setup.Run(iso, (_, _) => { }, default)); }
    finally
    {
        access.RemoveAccessRule(deny);
        data.SetAccessControl(access);
    }
    await setup.Run(iso, (_, _) => { }, default);
    Same(SetupNeed.Nothing, setup.Need());
});

await Check("Says when the download is incomplete", async () =>
{
    var (home, setup, iso) = NewSetup("incomplete", "ok");
    File.Move(Path.Combine(home, "bin", "extractor.exe"), Path.Combine(home, "bin", "elsewhere.exe"));
    await ProblemAsync("Some of ReJak's files are missing", () => setup.Run(iso, (_, _) => { }, default));
    Same(SetupNeed.Disc, setup.Need());
});

await Check("Makes the same sounds as prepare_sounds.py", () =>
{
    var bank = Path.Combine(FindCheckout(), "iso_data", "jak1", "SBK", "COMMON.SBK");
    var reference = Path.Combine(FindCheckout(), "out", "launcher", "sounds");
    if (!File.Exists(bank) || !Directory.Exists(reference)) return Skip("needs this checkout's disc data");
    var made = Folder("sounds");
    DiscSounds.Write(bank, made, overwrite: true);
    foreach (var name in new[] { "move", "confirm", "back", "adjust" })
        True(File.ReadAllBytes(Path.Combine(made, name + ".wav")).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(reference, name + ".wav"))), name);
    // Existing files are left alone in a checkout.
    File.WriteAllText(Path.Combine(made, "move.wav"), "mine");
    DiscSounds.Write(bank, made, overwrite: false);
    Same("mine", File.ReadAllText(Path.Combine(made, "move.wav")));
    return Task.CompletedTask;
});

await Check("Makes the same lettering as prepare_menu.py", () =>
{
    var textures = args.Length > 0 ? args[0] : Path.Combine(FindCheckout(), "out", "launcher", "textures");
    var reference = Path.Combine(FindCheckout(), "out", "launcher", "scenes");
    if (!File.Exists(Path.Combine(textures, "ascii.24lo.png")) || !Directory.Exists(reference)) return Skip("needs this checkout's textures");
    var made = Folder("scenes");
    var clock = Stopwatch.StartNew();
    DiscArt.Write(textures, made, overwrite: true);
    Console.WriteLine($"      drawn in {clock.ElapsedMilliseconds} ms");
    foreach (var name in new[] { "Lettering", "DebugLettering", "Corners" })
    {
        var (mine, theirs) = (Pixels(Path.Combine(made, name + ".png")), Pixels(Path.Combine(reference, name + ".png")));
        Same(theirs.Length, mine.Length);
        long total = 0;
        int far = 0;
        for (int i = 0; i < mine.Length; i++)
        {
            int off = Math.Abs(mine[i] - theirs[i]);
            total += off;
            if (off > 24) far++;
        }
        Console.WriteLine($"      {name}: average difference {(double)total / mine.Length:0.000} of 255, {100.0 * far / mine.Length:0.000}% above 24");
        True((double)total / mine.Length < 1 && far < mine.Length / 200, name);
    }
    return Task.CompletedTask;
});

Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

async Task Check(string name, Func<Task> body)
{
    try
    {
        await body();
        passed++;
        Console.WriteLine($"PASS  {name}");
    }
    catch (Exception error)
    {
        failed++;
        Console.WriteLine($"FAIL  {name}\n      {error.GetType().Name}: {error.Message}\n{error.StackTrace}");
    }
}

static Task Skip(string why)
{
    Console.WriteLine($"      skipped, {why}");
    return Task.CompletedTask;
}

static void True(bool value, string what = "condition") { if (!value) throw new Exception($"Expected {what} to hold."); }
static void False(bool value) => True(!value);
static void Same<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected <{expected}> but got <{actual}>.");
}

static void Problem(string expected, Action action)
{
    try { action(); }
    catch (SetupException error)
    {
        Same(expected, error.Problem);
        True(error.Advice.Length > 0);
        return;
    }
    throw new Exception($"Expected \"{expected}\".");
}

static async Task ProblemAsync(string expected, Func<Task> action)
{
    try { await action(); }
    catch (SetupException error)
    {
        Same(expected, error.Problem);
        return;
    }
    throw new Exception($"Expected \"{expected}\".");
}

string Folder(string name) => Directory.CreateDirectory(Path.Combine(run, name)).FullName;

// A junction, because Windows only makes symbolic links in Developer Mode.
static void Link(string link, string target)
{
    using var make = Process.Start(new ProcessStartInfo("cmd.exe") { Arguments = $"/d /c mklink /J \"{link}\" \"{target}\"", RedirectStandardOutput = true })!;
    make.WaitForExit();
    True(File.Exists(Path.Combine(link, "important.txt")), "the test link");
}

string NewDownload(string name, string build)
{
    var home = Folder(name);
    foreach (var part in new[] { "bin", "data", "launcher" }) Directory.CreateDirectory(Path.Combine(home, part));
    File.WriteAllText(Path.Combine(home, "data", Installation.BuildFile), build + "\n");
    return home;
}

(string Home, GameSetup Setup, string Iso) NewSetup(string name, string behaviour)
{
    var home = NewDownload(name, "build-a");
    // The stand-in importer is this program. Its libraries have to sit beside it.
    foreach (var file in Directory.GetFiles(AppContext.BaseDirectory))
        File.Copy(file, Path.Combine(home, "bin", Path.GetFileName(file)));
    File.Copy(Path.ChangeExtension(typeof(FakeImporter).Assembly.Location, ".exe"), Path.Combine(home, "bin", "extractor.exe"));
    File.WriteAllText(Path.Combine(home, "data", "importer.txt"), behaviour);
    var iso = Path.Combine(home, "My disc (USA).iso");
    File.WriteAllBytes(iso, Disc("SCUS_971.24"));
    return (home, NewSetupIn(home), iso);
}

GameSetup NewSetupIn(string home) => new(Installation.Download(home, Path.Combine(run, "safe-profiles")));

static T WithAppData<T>(string folder, Func<T> action)
{
    var before = Environment.GetEnvironmentVariable("APPDATA");
    Environment.SetEnvironmentVariable("APPDATA", folder);
    try { return action(); }
    finally { Environment.SetEnvironmentVariable("APPDATA", before); }
}

static bool HasExited(int id)
{
    try
    {
        using var process = Process.GetProcessById(id);
        return process.WaitForExit(3000);
    }
    catch (ArgumentException) { return true; }
}

static byte[] Pixels(string file)
{
    var image = new FormatConvertedBitmap(BitmapFrame.Create(new Uri(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
    var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
    image.CopyPixels(pixels, image.PixelWidth * 4, 0);
    for (int i = 0; i < pixels.Length; i += 4) // Colour means nothing where it's transparent.
        for (int k = 0; k < 3; k++) pixels[i + k] = (byte)(pixels[i + k] * pixels[i + 3] / 255);
    return pixels;
}

static string FindCheckout()
{
    for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        if (File.Exists(Path.Combine(folder.FullName, "CMakeLists.txt")) && Directory.Exists(Path.Combine(folder.FullName, "launcher")))
            return folder.FullName;
    throw new DirectoryNotFoundException("Run these checks from the ReJak project.");
}

static int IndexOfEntry(byte[] disc, string name) => disc.AsSpan().IndexOf(Encoding.ASCII.GetBytes(name)) - 33;

// The smallest image with the parts that matter: a volume, a root folder, SYSTEM.CNF and a DGO folder.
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

/// <summary>Prints what the real importer prints and leaves the files it would leave.</summary>
internal static class FakeImporter
{
    public static int Run(string[] args)
    {
        var project = args[Array.IndexOf(args, "--proj-path") + 1];
        var behaviour = File.ReadAllText(Path.Combine(project, "importer.txt")).Trim();
        File.WriteAllLines(Path.Combine(project, "arguments.txt"), args);
        File.WriteAllText(Path.Combine(project, "process.txt"), Environment.ProcessId.ToString());
        bool disc = args.Contains("--extract");
        var temporary = Path.Combine(project, "iso_data", "_temp");
        if (disc)
        {
            Directory.CreateDirectory(temporary);
            File.WriteAllText(Path.Combine(temporary, "half.bin"), "partial copy");
        }
        foreach (var line in Output(disc, disc ? new FileInfo(args[0]).Length : 0))
        {
            if (line.StartsWith("[34:26] [info] Detected"))
            {
                if (behaviour.StartsWith("exit ")) return int.Parse(behaviour[5..]);
                Directory.Delete(temporary, recursive: true);
                Put(project, "iso_data/jak1/DGO/GAME.CGO");
                Put(project, "iso_data/jak1/buildinfo.json");
            }
            if (behaviour == "quiet" && line.Contains("[ 60%]"))
            {
                Console.WriteLine("Build failed on goal_src/jak1/engine/target/target.gc");
                return 0;
            }
            Console.Write(line + (line.StartsWith('[') && line.Contains('%') ? "\r" : "\n"));
            Console.Out.Flush();
            if (behaviour == "slow") Thread.Sleep(60);
        }
        foreach (var file in new[]
                 {
                     "KERNEL.CGO", "GAME.CGO", "TIT.DGO", "INT.DGO", "VI1.DGO", "MIS.DGO", "TRA.DGO", "TRA.VIS", "VAGDIR.AYB", "VAGWAD.ENG",
                 })
            if (behaviour != "missing" || file != "TRA.DGO") Put(project, "out/jak1/iso/" + file);
        foreach (var file in new[] { "GAME", "title", "intro", "village1", "misty", "training" }) Put(project, $"out/jak1/fr3/{file}.fr3");
        Put(project, "game/graphics/opengl_renderer/shaders/collision.frag");
        return 0;
    }

    private static void Put(string project, string file)
    {
        var path = Path.Combine(project, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "content");
    }

    // Lines copied from a real import, thinned out.
    public static IEnumerable<string> Output(bool withDisc, long bytes)
    {
        yield return "[34:15] [info] Working Directory - C:/ReJak/data";
        if (withDisc)
        {
            for (int i = 0; i < 10; i++) yield return $"[34:16] [info] Extracting FILE{i}.DGO, size 0x{bytes / 10:x} offset 0x{i * 4096:x}...";
            yield return "[34:26] [info] Detected Game Metadata:";
        }
        yield return "[34:28] [info] Setting up object file DB...";
        yield return "[34:32] [info] Processing Link Data...";
        foreach (var level in "GAME TIT JUB ROB FIN VI1 VI2 VI3 BEA MIS SWA SNO SUN LAV CIT MAI OGR ROL TRA FIC JUN DAR INT DEM KERNEL".Split(' '))
            yield return $"[34:34] [info] Processing {level}.{(level is "GAME" or "KERNEL" ? "CGO" : "DGO")}...";
        yield return "[34:36] [info] set iso_data_dir to C:/ReJak/data/iso_data/jak1";
        for (int percent = 0; percent <= 100; percent += 2) yield return $"[{percent,3}%] [goalc   ] 0.022 goal_src/jak1/engine/math/file{percent}.gc";
        yield return "Successfully built all 1317 targets in 41.412s";
    }
}
