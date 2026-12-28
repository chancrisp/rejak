using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ReJak.Launcher.Tests;

// Exercise the actual WPF message route without sending global keystrokes or running the game.
internal static class LauncherInputChecks
{
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, int key, int flags);

    [DllImport("TestPad.dll")]
    private static extern void SetButtons(ushort held);

    [DllImport("TestPad.dll")]
    private static extern uint SampleCount();

    private static async Task WaitForPad()
    {
        // Wait for a transition and a second poll with the same state.
        var target = SampleCount() + 2;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (SampleCount() < target)
            await Task.Delay(10, timeout.Token);
    }

    [STAThread]
    private static int Main()
    {
        var pad = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "TestPad.dll"));
        NativeLibrary.SetDllImportResolver(typeof(MainWindow).Assembly,
            (name, _, _) => name == "xinput1_4.dll" ? pad : IntPtr.Zero);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var root = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
        var window = new MainWindow(root)
        {
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -16000, Top = -16000
        };
        var play = (Button)window.FindName("Play");
        int clicks = 0, failures = 0, checks = 0;
        // Stop at the command itself. No game files or user profile are required.
        EventManager.RegisterClassHandler(typeof(Button), Button.ClickEvent, new RoutedEventHandler((sender, e) =>
        {
            if (sender != play) return;
            e.Handled = true;
            clicks++;
        }));

        void Check(int expected, string label)
        {
            checks++;
            if (clicks != expected)
            {
                Console.Error.WriteLine($"{label}: expected {expected} Play commands, got {clicks}.");
                failures++;
            }
            clicks = 0;
        }

        void ReturnToPlay(ushort held = 0)
        {
            window.Hide();
            SetButtons(held);
            window.Show();
            window.Activate();
            if (!play.Focus() || !window.IsActive)
                throw new InvalidOperationException("The test needs an active Windows desktop.");
        }

        async Task KeyMessage(Key key, bool held = false, bool release = false)
        {
            int flags = 1 | (held || release ? 1 << 30 : 0) | (release ? 1 << 31 : 0);
            if (!PostMessage(new WindowInteropHelper(window).Handle, release ? 0x101 : 0x100,
                             KeyInterop.VirtualKeyFromKey(key), flags))
                throw new InvalidOperationException("Could not send the test key to the launcher.");
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }

        window.ContentRendered += Run;
        async void Run(object? sender, EventArgs e)
        {
            window.ContentRendered -= Run;
            try
            {
                foreach (var key in new[] { Key.Enter, Key.Space })
                {
                    ReturnToPlay();
                    await KeyMessage(key, held: true);
                    await KeyMessage(key, held: true);
                    await KeyMessage(key, release: true);
                    Check(0, $"Held {key} from the game");
                    await KeyMessage(key);
                    Check(1, $"Fresh {key}");
                    // The release went to the game. WPF never received it.
                    ReturnToPlay();
                    await KeyMessage(key);
                    await KeyMessage(key, release: true);
                    Check(1, $"Fresh {key} after missing key-up");
                }

                // Changing Visibility synchronously exercises a return before Windows
                // delivers a possible second Activated event on the dispatcher.
                await WaitForPad();
                window.Visibility = Visibility.Hidden;
                SetButtons(0x1000);
                var beforeReturn = SampleCount();
                window.Visibility = Visibility.Visible;
                checks++;
                if (!window.IsActive || SampleCount() == beforeReturn)
                {
                    Console.Error.WriteLine("Expected held buttons to be sampled on return to an active window.");
                    failures++;
                }
                // Finish the queued native Hide/Show before waiting on the active window's timer.
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                window.Activate();
                play.Focus();
                await WaitForPad();
                Check(0, "Visibility change while A is held");
                SetButtons(0);
                await WaitForPad();

                foreach (ushort button in new ushort[] { 0x1000, 0x10 }) // A, Start
                {
                    ReturnToPlay(button);
                    await WaitForPad();
                    Check(0, $"Held button {button:X}");
                    SetButtons(0);
                    await WaitForPad();
                    SetButtons(button);
                    await WaitForPad();
                    Check(1, $"Released and pressed button {button:X} again");
                    ReturnToPlay();
                    SetButtons(button);
                    await WaitForPad();
                    Check(1, $"Immediate press {button:X}");
                    SetButtons(0);
                    await WaitForPad();
                }

                await KeyMessage(Key.Right);
                await KeyMessage(Key.Right, release: true);
                if (((RadioButton)window.FindName("Reimagined")).IsChecked == true)
                    throw new InvalidOperationException("A mode that is coming soon can't be selected.");
                ((Button)window.FindName("Settings")).Focus();
                await KeyMessage(Key.Right, held: true);
                await KeyMessage(Key.Right, release: true);
                if (!((Button)window.FindName("ControlsButton")).IsFocused)
                    throw new InvalidOperationException("Arrow key repeat should still change the selection.");
                Check(0, "Arrow navigation");
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                failures++;
            }
            finally
            {
                window.Close();
                Console.WriteLine($"Launcher input checks: {checks} checked, {failures} failed.");
                app.Shutdown(failures == 0 ? 0 : 1);
            }
        }
        return app.Run(window);
    }
}
