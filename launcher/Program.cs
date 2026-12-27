using System.Diagnostics;
using System.Windows;
using System.Runtime.InteropServices;

namespace ReJak.Launcher;

internal static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr window, int command);

    [STAThread]
    public static void Main()
    {
        using var single = new Mutex(true, @"Local\ReJak.EditionPicker", out var first);
        if (!first)
        {
            // A second shortcut click should bring back the existing window, including a minimized one.
            foreach (var name in new[] { "ReJak", "ReJak.Launcher" })
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero)
                        continue;
                    ShowWindowAsync(process.MainWindowHandle, 9); // SW_RESTORE
                    SetForegroundWindow(process.MainWindowHandle);
                    return;
                }
            }
            return;
        }

        var app = new Application();
        if (Installation.Find(AppContext.BaseDirectory) is not { } installation)
        {
            MessageBox.Show("Some of ReJak's files are missing. Unzip the whole download again.", "ReJak",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        app.Run(new MainWindow(installation));
    }
}
