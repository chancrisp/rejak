using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ReJak.Launcher;

public enum SetupNeed { Nothing, Rebuild, Disc }

public enum SetupStage { Disc, Levels, Game }

/// <summary>Follows the importer's own output. The shares of the bar come from a timed 63-second import.</summary>
public sealed partial class ImportProgress(long discBytes)
{
    // Where each stage starts on the bar.
    private const double Levels = .20, Game = .34;
    private const int LevelFiles = 25; // DGO files the importer lists for Jak 1.

    private long _copied;
    private int _levels;

    public SetupStage Stage { get; private set; } = discBytes > 0 ? SetupStage.Disc : SetupStage.Levels;
    public double Fraction { get; private set; }

    /// <summary>The importer exits normally even when the last step fails, so this is the only sign that it finished.</summary>
    public bool Finished { get; private set; }

    [GeneratedRegex(@"Extracting \S+, size 0x([0-9a-f]+)")]
    private static partial Regex Copied();

    [GeneratedRegex(@"Processing \S+\.[CD]GO\.\.\.")]
    private static partial Regex Level();

    [GeneratedRegex(@"^\[\s*(\d{1,3})%\]")]
    private static partial Regex Built();

    /// <summary>Returns true when the line moved the bar.</summary>
    public bool Read(string line)
    {
        double before = Fraction;
        if (Stage == SetupStage.Disc && Copied().Match(line) is { Success: true } copied)
        {
            _copied += Convert.ToInt64(copied.Groups[1].Value, 16);
            Move(SetupStage.Disc, Levels * _copied / discBytes);
        }
        else if (line.Contains("Setting up object file DB"))
            Move(SetupStage.Levels, Levels);
        else if (Stage == SetupStage.Levels && Level().IsMatch(line))
            Move(SetupStage.Levels, Levels + (Game - Levels) * Math.Min(1, (4.0 + ++_levels) / (4 + LevelFiles)));
        else if (Built().Match(line) is { Success: true } built)
            Move(SetupStage.Game, Game + (.98 - Game) * Math.Min(100, int.Parse(built.Groups[1].Value)) / 100);
        else if (line.Contains("Successfully built all "))
            Finished = true;
        return Fraction > before;
    }

    private void Move(SetupStage stage, double fraction)
    {
        if (stage > Stage) Stage = stage;
        Fraction = Math.Clamp(fraction, Fraction, 1);
    }
}

/// <summary>
/// Turns the player's disc image into game files with the importer. Expected failures are SetupException.
/// Nothing here touches the profiles or the disc image itself.
/// </summary>
public sealed class GameSetup(Installation installation)
{
    // Measured: 1.4 GB of disc data, kept twice while it is copied, then 2.1 GB of game files.
    private const long DiscSpace = 4_000_000_000, RebuildSpace = 2_500_000_000;

    private string DiscFolder => Path.Combine(installation.Project, "iso_data", "jak1");
    private string TemporaryDisc => Path.Combine(installation.Project, "iso_data", "_temp");
    private string GameFolder => Path.Combine(installation.Project, "out", "jak1");
    private string Textures => Path.Combine(installation.Art, "textures");

    // Written last, inside the folder it vouches for. An interrupted setup never has one.
    private string Stamp => Path.Combine(GameFolder, "rejak-build.txt");

    public SetupNeed Need()
    {
        // A checkout without the importer goes straight to the menu, where Play names any missing files.
        if (!installation.IsDownload && !File.Exists(installation.Importer))
            return SetupNeed.Nothing;
        if (EditionStore.HasGameData(installation.Project) &&
            (!installation.IsDownload || File.Exists(Stamp) && File.ReadAllText(Stamp).Trim() == installation.Build))
            return SetupNeed.Nothing;
        // The importer writes buildinfo.json after everything else on the disc.
        return new FileInfo(Path.Combine(DiscFolder, "buildinfo.json")) is { Exists: true, Length: > 0 } &&
               Directory.Exists(Path.Combine(DiscFolder, "DGO"))
            ? SetupNeed.Rebuild
            : SetupNeed.Disc;
    }

    /// <summary>Imports a disc image, or rebuilds from the disc data already here when <paramref name="iso"/> is null.</summary>
    public async Task Run(string? iso, Action<SetupStage, double> report, CancellationToken cancel)
    {
        if (!File.Exists(installation.Importer))
            throw new SetupException("Some of ReJak's files are missing", "Unzip the whole download again");
        long discBytes = 0;
        if (iso is not null)
        {
            await Task.Run(() => DiscImage.Check(iso), cancel);
            discBytes = new FileInfo(iso).Length;
        }
        CheckFolder(iso is null ? RebuildSpace : DiscSpace);
        cancel.ThrowIfCancellationRequested();

        await Task.Run(() =>
        {
            Directory.CreateDirectory(GameFolder); // Not there yet in a new download.
            File.Delete(Stamp);
            // Unzipped files can be older than the game built from the last version, and the
            // importer only compares dates. Start clean so an update can't leave old code behind.
            if (installation.IsDownload)
                foreach (var name in new[] { "iso", "obj", "fr3" })
                    Remove(Path.Combine(GameFolder, name));
            Directory.CreateDirectory(Textures);
        }, cancel);

        try
        {
            await Import(iso, new ImportProgress(discBytes), report, cancel);
            await Task.Run(MakeArt, cancel);
            if (installation.Build is { } build)
                await File.WriteAllTextAsync(Stamp, build, cancel);
            report(SetupStage.Game, 1);
        }
        finally
        {
            await RemoveTemporaryDisc();
        }
    }

    private async Task Import(string? iso, ImportProgress progress, Action<SetupStage, double> report, CancellationToken cancel)
    {
        string[] steps = iso is null
            ? [DiscFolder, "--decompile", "--compile"]
            : [iso, "--extract", "--validate", "--decompile", "--compile"];
        var start = new ProcessStartInfo(installation.Importer)
        {
            WorkingDirectory = installation.Project,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in (string[])[.. steps, "--proj-path", installation.Project, "--menu-textures", Textures, "--disable-ansi"])
            start.ArgumentList.Add(argument);

        using var importer = new Process { StartInfo = start };
        var gate = new object();
        void Follow(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;
            lock (gate)
                if (progress.Read(e.Data))
                    report(progress.Stage, progress.Fraction);
        }
        importer.OutputDataReceived += Follow;
        importer.ErrorDataReceived += Follow;
        try
        {
            importer.Start();
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new SetupException("Windows blocked ReJak's import tool", "Check your antivirus, then try again", error);
        }
        using var job = new JobObject();
        job.Add(importer); // Closing the launcher, even by force, also stops the import.
        try { importer.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (InvalidOperationException) { } // Already finished.
        importer.BeginOutputReadLine();
        importer.BeginErrorReadLine();
        report(progress.Stage, 0);
        try
        {
            await importer.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            job.Stop();
            await importer.WaitForExitAsync(CancellationToken.None);
            throw;
        }

        if (importer.ExitCode != 0)
            throw Explain(importer.ExitCode);
        if (!progress.Finished || !EditionStore.HasGameData(installation.Project))
            throw Unfinished();
    }

    // ExtractorErrorCode in decompiler/extractor/extractor_util.h.
    private SetupException Explain(int code) => code switch
    {
        4000 or 4001 or 4020 => new("That isn't a Jak 1 disc", "Choose the ISO of your Jak 1 disc"),
        4002 or 4010 or 4011 or 4012 => new("ReJak doesn't recognize this copy", "Use an unmodified ISO of your Jak 1 disc"),
        4040 or 4041 => new("This ISO is incomplete", "Copy it from your disc again"),
        _ => Unfinished(),
    };

    private SetupException Unfinished() =>
        new("Setup couldn't finish", $"Try again. The details are in {(installation.IsDownload ? "data/log" : "the log folder")}");

    private void CheckFolder(long needed)
    {
        var probe = Path.Combine(installation.Project, $".rejak-{Guid.NewGuid():N}.tmp");
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new SetupException("ReJak can't save files in this folder", "Move the ReJak folder somewhere else, such as C:/Games", error);
        }
        long free;
        try { free = new DriveInfo(Path.GetPathRoot(installation.Project)!).AvailableFreeSpace; }
        catch (Exception error) when (error is ArgumentException or IOException) { return; } // Network folder.
        if (free < needed)
            throw new SetupException("There isn't enough free space",
                $"Free up {Math.Ceiling((needed - free) / 1e8) / 10:0.0} GB on drive {installation.Project[..1].ToUpperInvariant()} and try again");
    }

    // The launcher works without these, so a problem here never fails a finished setup.
    private void MakeArt()
    {
        foreach (var make in new Action[]
                 {
                     () => DiscArt.Write(Textures, Path.Combine(installation.Art, "scenes"), overwrite: installation.IsDownload),
                     () => DiscSounds.Write(Path.Combine(DiscFolder, "SBK", "COMMON.SBK"), Path.Combine(installation.Art, "sounds"),
                         overwrite: installation.IsDownload),
                 })
            try
            {
                make();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                                              or NotSupportedException or ArgumentException or FormatException
                                              or IndexOutOfRangeException) // A damaged sound bank.
            {
                Debug.WriteLine(error);
            }
    }

    private async Task RemoveTemporaryDisc()
    {
        for (int attempt = 0; attempt < 10; attempt++)
            try
            {
                await Task.Run(() => Remove(TemporaryDisc));
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(200); // Windows can hold files briefly after stopping the importer.
            }
        // The importer also clears this folder before it starts.
    }

    /// <summary>Removes a folder this class or the importer made. Never follows a link out of it.</summary>
    private static void Remove(string path)
    {
        var folder = new DirectoryInfo(path);
        if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) == 0)
            folder.Delete(recursive: true);
    }
}

/// <summary>Ties a child process to this one, so Windows ends it whenever the launcher ends.</summary>
internal sealed class JobObject : IDisposable
{
    private const int ExtendedLimits = 9;
    private const uint KillOnClose = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumMemory, MaximumMemory;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr security, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr job, uint code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private IntPtr _job = CreateJobObjectW(IntPtr.Zero, null);
    private Process? _process;

    public void Add(Process process)
    {
        _process = process;
        var limits = new Limits { Flags = KillOnClose };
        if (_job == IntPtr.Zero || !SetInformationJobObject(_job, ExtendedLimits, ref limits, Marshal.SizeOf<Limits>()))
            return;
        try { AssignProcessToJobObject(_job, process.Handle); }
        catch (InvalidOperationException) { } // Already finished.
    }

    public void Stop()
    {
        if (_job != IntPtr.Zero) TerminateJobObject(_job, 1);
        try { _process?.Kill(entireProcessTree: true); }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception
                                          or AggregateException) { } // Part of the tree may be exiting already.
    }

    public void Dispose()
    {
        if (_job != IntPtr.Zero) CloseHandle(_job);
        _job = IntPtr.Zero;
    }
}
