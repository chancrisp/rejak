using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace ReJak.Launcher;

internal static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    // A second copy only signals one of two actions to the matching launcher build.
    // No command line, paths or pointers cross the window boundary.
    private static readonly string Messages = $"ReJak.Jak2.{typeof(Program).Module.ModuleVersionId:N}";
    internal static readonly int ShowOriginal = RegisterWindowMessage(Messages + ".Original");
    internal static readonly int ShowReimagined = RegisterWindowMessage(Messages + ".Reimagined");

    private static Edition? RequestedEdition(string[] args)
    {
        bool Has(string flag) => args.Contains(flag, StringComparer.OrdinalIgnoreCase);
        if (Has("--jak3")) return Edition.Jak3;
        if (Has(EditionStore.Jak2ReimaginedFlag)) return Edition.Jak2Reimagined;
        return Has("--jak2") ? Edition.Jak2 : null;
    }

    private static bool CanRestore(IntPtr window, bool picker, GameTitle sideBuild, Edition? requested)
    {
        if (sideBuild != GameTitle.Jak2 || requested is not (Edition.Jak2 or Edition.Jak2Reimagined)) return true;
        if (!picker) return false;

        // Restore only when an idle picker accepted the request. Bound the wait if it is busy.
        const uint abortIfHung = 0x0002;
        int message = requested == Edition.Jak2 ? ShowOriginal : ShowReimagined;
        return message != 0 && SendMessageTimeout(window, message, IntPtr.Zero, IntPtr.Zero,
            abortIfHung, 1500, out var accepted) != IntPtr.Zero && accepted == (IntPtr)1;
    }

    [STAThread]
    public static void Main()
    {
        if (Installation.Find(AppContext.BaseDirectory) is not { } installation)
        {
            MessageBox.Show("Some of ReJak's files are missing. Unzip the whole download again.", "ReJak",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // The side build can be opened from a pin with no arguments, while a
        // Jak 1 launcher from a different build is already running.
        var sideBuild = new DirectoryInfo(AppContext.BaseDirectory).Name.ToLowerInvariant() switch
        {
            "launcher-jak3" => GameTitle.Jak3,
            "launcher-jak2" => GameTitle.Jak2,
            _ => GameTitle.Jak1,
        };
        var mutex = @"Local\ReJak.EditionPicker" + (sideBuild == GameTitle.Jak1 ? "" : "." + sideBuild);
        var requested = RequestedEdition(Environment.GetCommandLineArgs());
        using var single = new Mutex(true, mutex, out var first);
        if (!first)
        {
            // A second shortcut click should bring back the existing window, including a minimized one.
            foreach (var name in new[] { "ReJak.Launcher", "ReJak" })
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.Id == Environment.ProcessId) continue;
                    try
                    {
                        var window = process.MainWindowHandle;
                        if (window == IntPtr.Zero) continue;
                        bool picker = name == "ReJak.Launcher";
                        var expected = picker ? Environment.ProcessPath : installation.GameProgram(sideBuild);
                        if (expected is null || !string.Equals(process.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!CanRestore(window, picker, sideBuild, requested)) return;
                        ShowWindowAsync(window, 9); // SW_RESTORE
                        SetForegroundWindow(window);
                        return;
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                    {
                        continue;
                    }
                }
            }
            return;
        }

        var app = new Application();
        app.Run(new MainWindow(installation, requested?.Game() ?? sideBuild, requested == Edition.Jak2Reimagined));
    }
}
