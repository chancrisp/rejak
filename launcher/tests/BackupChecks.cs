using System.Diagnostics;
using ReJak.Launcher;

// Run from the repository root. Everything is synthetic and stays under the ignored out/ folder.
if (!File.Exists("launcher/FaithfulBackups.cs"))
    throw new InvalidOperationException("Run this from the repository root.");
var run = Path.GetFullPath($"out/backup-checks-{DateTime.Now:yyyyMMddHHmmss}-{Guid.NewGuid():N}");
Directory.CreateDirectory(run);
const string Card = "BASCUS-97124AYBABTU!";
const int BankSize = 0x10800; // 64 KiB of data plus two 1 KiB headers.
var failed = 0;

Check("missing profile and missing saves are skipped", () =>
{
    var profile = Path.Combine(run, "never-created", ".rejak-player");
    Equal(null, FaithfulBackups.Capture(profile));
    True(!Directory.Exists(profile), "profile was created");
    profile = NewProfile("no-saves", createSaves: false);
    Equal(null, FaithfulBackups.Capture(profile));
    True(!Directory.Exists(Backups(profile)), "backups was created");
});

Check("empty saves are skipped", () =>
{
    var profile = NewProfile("empty");
    Equal(null, FaithfulBackups.Capture(profile));
    WriteBank(profile, 0, []);
    Equal(null, FaithfulBackups.Capture(profile));
    True(!Directory.Exists(Backups(profile)), "backups was created");
});

Check("all four slots, both banks and other files are copied exactly", () =>
{
    var profile = NewProfile("slots");
    for (var bank = 0; bank < 8; bank++)
        WriteBank(profile, bank, Bank(bank));
    File.WriteAllText(Path.Combine(Saves(profile), Card, "icon.sys"), "icon");
    File.WriteAllText(Path.Combine(Saves(profile), "note.txt"), "note");
    var before = Tree(Saves(profile));
    var snapshot = Taken(profile);
    Same(before, Tree(snapshot));
    Same(before, Tree(Saves(profile)));
    Equal(10, before.Count);
    True(Path.GetFileName(snapshot).StartsWith($"jak1-saves-{DateTime.Now:yyyy-MM-dd}_"), snapshot);
    Equal(Backups(profile), Path.GetDirectoryName(snapshot));
    Equal(File.GetLastWriteTimeUtc(BankPath(profile, 3)), File.GetLastWriteTimeUtc(Path.Combine(snapshot, Card, "bank3.bin")));
});

Check("unchanged and previously seen saves add nothing; changes keep old backups", () =>
{
    var profile = NewProfile("history");
    WriteBank(profile, 0, Bank(1));
    var first = Taken(profile);
    var firstTree = Tree(first);
    Equal(null, FaithfulBackups.Capture(profile));
    File.SetLastWriteTimeUtc(BankPath(profile, 0), DateTime.UtcNow.AddHours(1));
    Equal(null, FaithfulBackups.Capture(profile));
    WriteBank(profile, 1, Bank(2));
    var second = Taken(profile);
    File.Delete(BankPath(profile, 1));
    Equal(null, FaithfulBackups.Capture(profile + Path.DirectorySeparatorChar));
    Same(firstTree, Tree(first));
    Equal(2, Tree(second).Count);
    Equal(2, Directory.GetFileSystemEntries(Backups(profile)).Length);
});

Check("same bytes in a different slot are a different backup", () =>
{
    var profile = NewProfile("moved-slot");
    WriteBank(profile, 0, Bank(1));
    Taken(profile);
    File.Move(BankPath(profile, 0), BankPath(profile, 2));
    Taken(profile);
});

Check("an altered backup is left alone and replaced by a new one", () =>
{
    var profile = NewProfile("altered");
    WriteBank(profile, 0, Bank(1));
    var first = Taken(profile);
    File.WriteAllText(Path.Combine(first, Card, "bank0.bin"), "altered");
    var second = Taken(profile);
    Same(Tree(Saves(profile)), Tree(second));
    Equal("altered", File.ReadAllText(Path.Combine(first, Card, "bank0.bin")));
    Equal(null, FaithfulBackups.Capture(profile));
});

Check("a damaged save is still copied exactly, beside the older backup", () =>
{
    var profile = NewProfile("damaged");
    WriteBank(profile, 0, Bank(1));
    var good = Taken(profile);
    WriteBank(profile, 0, [1, 2, 3]);
    Same(Tree(Saves(profile)), Tree(Taken(profile)));
    Equal(BankSize, (int)new FileInfo(Path.Combine(good, Card, "bank0.bin")).Length);
});

Check("a locked bank fails the whole capture, then succeeds on retry", () =>
{
    var profile = NewProfile("locked");
    WriteBank(profile, 0, Bank(1));
    WriteBank(profile, 1, Bank(2));
    using (new FileStream(BankPath(profile, 1), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Throws<IOException>(() => FaithfulBackups.Capture(profile));
    True(!Directory.Exists(Backups(profile)), "a partial backup was left");
    Equal(2, Tree(Taken(profile)).Count);
});

Check("oversized player data stops before creating any backup", () =>
{
    var profile = NewProfile("oversize");
    var path = Path.Combine(Saves(profile), "large.bin");
    using (var file = File.Create(path)) file.SetLength(32 * 1024 * 1024 + 1);
    Throws<IOException>(() => FaithfulBackups.Capture(profile));
    True(!Directory.Exists(Backups(profile)), "created a partial backup");
    using var unlocked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
    Equal(32L * 1024 * 1024 + 1, unlocked.Length);
});

Check("a failed write never publishes a partial backup or changes existing files", () =>
{
    var profile = NewProfile("denied");
    WriteBank(profile, 0, Bank(1));
    var first = Taken(profile);
    var firstTree = Tree(first);
    WriteBank(profile, 1, Bank(2));
    var before = Tree(Saves(profile));
    // Folders can still be created, but not the files in them.
    Execute("icacls", Backups(profile), "/deny", "*S-1-1-0:(CI)(WD)");
    try
    {
        Throws<IOException>(() => FaithfulBackups.Capture(profile));
    }
    finally
    {
        Execute("icacls", Backups(profile), "/remove:d", "*S-1-1-0");
    }
    Equal(1, Directory.GetDirectories(Backups(profile), "jak1-saves-*").Length);
    Equal(1, Directory.GetDirectories(Backups(profile), "incomplete-*").Length);
    Same(firstTree, Tree(first));
    Same(before, Tree(Saves(profile)));
    Taken(profile);
});

Check("a full backup restores into a clean writable saves folder", () =>
{
    var profile = NewProfile("restore");
    WriteBank(profile, 0, Bank(1));
    WriteBank(profile, 1, Bank(2));
    var snapshot = Taken(profile);
    var restored = NewProfile("restored");
    Directory.CreateDirectory(Path.Combine(Saves(restored), Card));
    foreach (var path in Directory.GetFiles(Path.Combine(snapshot, Card)))
        File.Copy(path, Path.Combine(Saves(restored), Card, Path.GetFileName(path)));
    Same(Tree(Saves(profile)), Tree(Saves(restored)));
    WriteBank(restored, 1, Bank(3));
    Same(Tree(Saves(profile)), Tree(snapshot));
});

Check("a file in place of a folder is reported and kept", () =>
{
    var profile = NewProfile("blocked");
    WriteBank(profile, 0, Bank(1));
    File.WriteAllText(Backups(profile), "mine");
    Throws<IOException>(() => FaithfulBackups.Capture(profile));
    Equal("mine", File.ReadAllText(Backups(profile)));
    profile = NewProfile("blocked-saves", createSaves: false);
    File.WriteAllText(Saves(profile), "mine");
    Throws<IOException>(() => FaithfulBackups.Capture(profile));
});

Check("links are refused at every level and their targets untouched", () =>
{
    var outside = Path.Combine(run, "outside");
    Directory.CreateDirectory(outside);
    File.WriteAllText(Path.Combine(outside, "bank0.bin"), "outside");

    var saves = NewProfile("link-saves", createSaves: false);
    Junction(Saves(saves), outside);
    var card = NewProfile("link-card");
    WriteBank(card, 0, Bank(1));
    Junction(Path.Combine(Saves(card), "linked"), outside);
    var backups = NewProfile("link-backups");
    WriteBank(backups, 0, Bank(1));
    Junction(Backups(backups), outside);
    var real = NewProfile("link-target");
    WriteBank(real, 0, Bank(1));
    var profile = Path.Combine(run, "link-profile", ".rejak-player");
    Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
    Junction(profile, real);

    foreach (var path in new[] { saves, card, backups, profile })
        Throws<IOException>(() => FaithfulBackups.Capture(path));
    Equal(1, Directory.GetFileSystemEntries(outside).Length);
    True(!Directory.Exists(Backups(real)), "wrote through a linked profile");
});

Check("other profiles and relative paths are refused", () =>
{
    var other = Path.Combine(run, "other", ".rejak-reimagined");
    Directory.CreateDirectory(Path.Combine(other, "OpenGOAL", "jak1", "saves"));
    File.WriteAllText(Path.Combine(other, "OpenGOAL", "jak1", "saves", "bank0.bin"), "x");
    Throws<ArgumentException>(() => FaithfulBackups.Capture(other));
    True(!Directory.Exists(Backups(other)), "wrote to another profile");
    Throws<ArgumentException>(() => FaithfulBackups.Capture(".rejak-player"));
    Throws<ArgumentException>(() => FaithfulBackups.Capture(""));
});

Console.WriteLine(failed == 0 ? "All backup checks passed." : $"{failed} backup checks failed.");
Console.WriteLine(run);
return failed == 0 ? 0 : 1;

void Check(string name, Action action)
{
    try
    {
        action();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"FAIL {name}\n{e}");
    }
}

string NewProfile(string name, bool createSaves = true)
{
    var profile = Path.Combine(run, name, ".rejak-player");
    Directory.CreateDirectory(createSaves ? Saves(profile) : Path.GetDirectoryName(Saves(profile))!);
    return profile;
}

static string Saves(string profile) => Path.Combine(profile, "OpenGOAL", "jak1", "saves");
static string Backups(string profile) => Path.Combine(profile, "backups");
static string BankPath(string profile, int bank) => Path.Combine(Saves(profile), Card, $"bank{bank}.bin");

static byte[] Bank(int seed)
{
    var bytes = new byte[BankSize];
    new Random(seed).NextBytes(bytes);
    return bytes;
}

static void WriteBank(string profile, int bank, byte[] content)
{
    Directory.CreateDirectory(Path.GetDirectoryName(BankPath(profile, bank))!);
    File.WriteAllBytes(BankPath(profile, bank), content);
}

static string Taken(string profile) =>
    FaithfulBackups.Capture(profile) ?? throw new Exception("Expected a new backup.");

static SortedDictionary<string, string> Tree(string root) => new(
    Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .ToDictionary(file => Path.GetRelativePath(root, file), file => Convert.ToHexString(File.ReadAllBytes(file))),
    StringComparer.Ordinal);

static void Same(SortedDictionary<string, string> expected, SortedDictionary<string, string> actual) =>
    True(expected.SequenceEqual(actual), "File trees differ.");

static void True(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

static void Equal<T>(T expected, T actual) =>
    True(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected {expected}, got {actual}.");

static void Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
    }
    catch (T e)
    {
        Console.WriteLine($"     {e.Message}");
        return;
    }
    throw new Exception($"Expected {typeof(T).Name}.");
}

static void Junction(string link, string target) => Execute("cmd", "/c", "mklink", "/J", link, target);

static void Execute(string program, params string[] arguments)
{
    using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
    process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    True(process.ExitCode == 0, $"{program} failed with {process.ExitCode}.");
}
