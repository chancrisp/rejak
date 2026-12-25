using System.Diagnostics;
using System.IO;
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
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
        if (!File.Exists(Path.Combine(root, "CMakeLists.txt")))
        {
            MessageBox.Show("Keep the launcher in the project's out\\launcher folder.", "ReJak",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        app.Run(new MainWindow(root));
    }
}
