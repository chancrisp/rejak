using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace ReJak.Launcher;

public partial class MainWindow : Window
{
    private readonly Installation installation;
    private readonly EditionStore store;
    private MenuSounds sounds;
    private bool playing;
    private Edition Selected => section switch
    {
        GameTitle.Jak3 => Edition.Jak3,
        GameTitle.Jak2 => Jak2Reimagined.IsChecked == true ? Edition.Jak2Reimagined : Edition.Jak2,
        _ => Reimagined.IsChecked == true ? Edition.Reimagined : Edition.Faithful,
    };
    private string EditionName => Selected.Label();

    public MainWindow(string root) : this(Installation.Checkout(root)) { }

    public MainWindow(Installation installation, GameTitle start = GameTitle.Jak1, bool jak2Reimagined = false)
    {
        MenuText.Load(installation.Art);
        InitializeComponent();
        this.installation = installation;
        store = new(installation);
        sounds = new(installation.Art);
        Closed += (_, _) => sounds.Dispose();
        Closing += FinishSetup;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(1120, Math.Min(area.Width * .95, area.Height * .95 * 16 / 9));
        Height = Width * 9 / 16;
        LoadFrame();
        BuildOptions();
        Faithful.IsChecked = true;
        (jak2Reimagined ? Jak2Reimagined : Jak2Original).IsChecked = true;
        InitializeSections(start);
        if (SystemParameters.ClientAreaAnimation)
            AddFireflies();
        Loaded += (_, _) => StartSetup();
        Closed += (_, _) => listener?.Dispose();
        Deactivated += (_, _) => { if (waiting is not null) StopWaiting(); };
        PreviewKeyDown += (_, _) => usingPad = false;
        PreviewMouseDown += (_, _) => usingPad = false;
        _ = new Gamepad(this, key =>
        {
            usingPad = true;
            if (IgnorePad(key)) return;
            if (MenuNotice.IsVisible || key != Key.Escape || !(Home.IsVisible || Setup.IsVisible && importing is null && !SetupBack.IsVisible)) Navigate(key);
        }, repeatVertical: () => DebugMenu.IsVisible || ControlsMenu.IsVisible || AtlasPage.IsVisible || ReplayPage.IsVisible);
    }

    // The menu frame comes from the player's own disc, so it isn't there before the import.
    private void LoadFrame()
    {
        var file = Path.Combine(installation.Art, "scenes", "Corners.png");
        if (!File.Exists(file)) return;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(file);
            bitmap.EndInit();
            bitmap.Freeze();
            Corners.Source = bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException)
        {
            Debug.WriteLine(ex);
        }
    }

    private void AddFireflies()
    {
        var random = new Random(47);
        for (int i = 0; i < 18; i++)
        {
            int size = random.Next(3, 8);
            var speck = new Ellipse
            {
                Width = size, Height = size, Opacity = 0,
                Fill = new RadialGradientBrush(Colors.LightYellow, Color.FromArgb(0, 255, 180, 26))
            };
            Canvas.SetLeft(speck, random.Next(25, 1140));
            Canvas.SetTop(speck, random.Next(262, 579));
            Embers.Children.Add(speck);
            var duration = TimeSpan.FromSeconds(random.Next(4, 9));
            var delay = TimeSpan.FromMilliseconds(random.Next(0, 4100));
            var drift = new TranslateTransform();
            speck.RenderTransform = drift;
            drift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -110, duration)
                { BeginTime = delay, RepeatBehavior = RepeatBehavior.Forever });
            speck.BeginAnimation(OpacityProperty, new DoubleAnimation(0, .9, duration / 2)
                { BeginTime = delay, AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }
    }

    private void FocusChoice(object sender, KeyboardFocusChangedEventArgs e) =>
        ((RadioButton)sender).IsChecked = true;

    private void ChooseEdition(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) sounds.Adjust();
        if (section == GameTitle.Jak2)
            Fade(Jak2Vista, Selected == Edition.Jak2Reimagined ? 1 : 0);
        else if (section == GameTitle.Jak1)
        {
            bool faithful = Selected == Edition.Faithful;
            Fade(FaithfulShade, faithful ? 0 : .34);
            Fade(ReimaginedShade, faithful ? .34 : 0);
        }
        AutomationProperties.SetName(Play, $"Play {EditionName}");
        AutomationProperties.SetName(ReplayButton, $"Replay {EditionName}");
        AutomationProperties.SetName(Settings, $"{EditionName} settings");
        AutomationProperties.SetName(ControlsButton, $"{EditionName} controls");
        AutomationProperties.SetName(AtlasButton, $"{EditionName} atlas");
        AutomationProperties.SetName(Trophies, $"{EditionName} trophies");
        AutomationProperties.SetName(DebugMode, sequel ? $"{EditionName} Debug Mode" : "Debug Mode");
    }

    private static void Fade(FrameworkElement layer, double target)
    {
        double start = layer.Opacity;
        layer.Opacity = target;
        if (layer.IsLoaded && SystemParameters.ClientAreaAnimation)
            layer.BeginAnimation(OpacityProperty, new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(180))
                { FillBehavior = FillBehavior.Stop });
    }

    private void CheckIdle(GameTitle? launchTitle = null)
    {
        var folder = Path.GetDirectoryName(installation.GameProgram(launchTitle ?? section))!;
        foreach (var name in new[] { "ReJak", "gk" })
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                if (process.Id == listener?.ProcessId) continue;
                string? filename;
                try { filename = process.MainModule?.FileName; }
                catch (InvalidOperationException) { continue; } // exited between enumeration and inspection
                catch (Win32Exception)
                {
                    throw new IOException("Windows couldn't check for a running game. Close any ReJak game windows and try again.");
                }
                if (string.Equals(filename, Path.Combine(folder, name + ".exe"), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Close the running game before playing or changing settings.");
            }
        }
    }

    private IInputElement? beforeNotice;
    private void Report(Exception error)
    {
        if (waiting is not null) StopWaiting();
        if (!MenuNotice.IsVisible) beforeNotice = Keyboard.FocusedElement;
        NoticeTitle.Text = SeedPage.IsVisible ? "The Last Seed" : EditionName;
        NoticeDescription.Text = error.Message.ReplaceLineEndings(" ");
        AutomationProperties.SetName(MenuNotice,error.Message);
        MenuNotice.Visibility = Visibility.Visible;
        NoticeBack.Focus();
    }

    private void DismissNotice(object sender, RoutedEventArgs args)
    {
        MenuNotice.Visibility = Visibility.Collapsed;
        if (beforeNotice is not UIElement { IsVisible:true, IsEnabled:true } focus || !focus.Focus())
            if (Home.IsVisible) Play.Focus();
        beforeNotice = null;
        sounds.Back();
    }

    // Debug Mode has no edition, and nothing to protect.
    private async Task ProtectSaves(Edition? edition, bool beforePlay)
    {
        if (edition is not (Edition.Faithful or Edition.Jak2 or Edition.Jak2Reimagined or Edition.Jak3)) return;
        try
        {
            CheckIdle();
            var profile = store.ProfilePath(edition.Value);
            await Task.Run(() => edition switch
            {
                Edition.Jak3 => FaithfulBackups.CaptureJak3(profile),
                Edition.Jak2 => FaithfulBackups.CaptureJak2(profile),
                Edition.Jak2Reimagined => FaithfulBackups.CaptureJak2Reimagined(profile),
                _ => FaithfulBackups.Capture(profile),
            });
        }
        catch (IOException error)
        {
            var message = beforePlay ? "Launch stopped. Resolve the backup error and try again."
                                     : "The game closed, but the latest saves could not be backed up.";
            throw new IOException($"{message}\n\n{error.Message}", error);
        }
    }

    private bool usingPad
    {
        get => (bool)Stage.GetValue(MenuArt.PadProperty);
        set
        {
            if (usingPad == value) return;
            Stage.SetValue(MenuArt.PadProperty,value);
            if (AtlasPage.IsVisible && !AtlasJournal.IsVisible) ShowMapDetail();
        }
    }

    private async void PlayGame(object sender, RoutedEventArgs e)
    {
        if (playing || !Home.IsVisible) return;
        if (NeedsJak3Setup()) return;
        var edition = Selected;
        if (await RunGame(() => store.Prepare(edition), edition)) Play.Focus();
    }

    /// <summary>Hides the launcher while the game runs. Reports any failure and returns false.</summary>
    private async Task<bool> RunGame(Func<ProcessStartInfo> prepare, Edition? edition, GameTitle? launchTitle = null)
    {
        sounds.Confirm();
        playing = true;
        IsEnabled = false;
        try
        {
            await ProtectSaves(edition, beforePlay: true);
            if (!IsLoaded || Dispatcher.HasShutdownStarted) return false;
            CheckIdle(launchTitle);
            var start = prepare();
            // The first button prompts match what Play was pressed with. After that the game follows the player.
            start.Environment["REJAK_INPUT"] = usingPad ? "controller" : "keyboard";
            using var game = Process.Start(start)
                ?? throw new IOException("Windows could not start ReJak. Check the Release build and try again.");
            Hide();
            await game.WaitForExitAsync();
            var exitError = game.ExitCode == 0 ? null :
                $"ReJak exited with code {game.ExitCode}. Check the newest {(launchTitle ?? section).Label()} log in {Path.Combine(installation.Project, "log")}.";
            try { await ProtectSaves(edition, beforePlay: false); }
            catch (IOException error) when (exitError != null)
            {
                throw new IOException($"{exitError}\n\n{error.Message}", error);
            }
            if (!IsLoaded || Dispatcher.HasShutdownStarted) return false;
            if (exitError != null) throw new IOException(exitError);
            IsEnabled = true;
            Show();
            Activate();
            return true;
        }
        catch (Exception error)
        {
            if (!IsLoaded || Dispatcher.HasShutdownStarted) return false;
            IsEnabled = true;
            if (!IsVisible) Show();
            Report(error);
            return false;
        }
        finally { playing = false; IsEnabled = true; }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(SelectJak2Shortcut);
        ComponentDispatcher.ThreadFilterMessage += FilterConfirm;
        Closed += (_, _) => ComponentDispatcher.ThreadFilterMessage -= FilterConfirm;

        // WPF misses key transitions while the game owns focus. The first repeat after
        // Quit can look like a new press, or a fresh press can look like a repeat.
        void FilterConfirm(ref MSG message, ref bool handled)
        {
            const int keyDown = 0x0100, enter = 0x0D, space = 0x20, wasDown = 1 << 30;
            if (message.hwnd == handle && message.message == keyDown &&
                message.wParam.ToInt32() is enter or space && (message.lParam.ToInt64() & wasDown) != 0)
                handled = true;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (waiting is not null)
        {
            CaptureKey(e);
            return;
        }
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.F1 or Key.F2 or Key.F3 or Key.F4 or Key.F5 or Key.F6 or Key.F7 or Key.Escape or Key.Enter or Key.Space
            || ((AtlasPage.IsVisible || ReplayPage.IsVisible || Collection.IsVisible || GamePicker.IsVisible) && e.Key is Key.PageUp or Key.PageDown) || (ControlsMenu.IsVisible && e.Key is Key.Delete or Key.Back))
        {
            e.Handled = true;
            if (!e.IsRepeat || e.Key is Key.Enter or Key.Space or Key.Left or Key.Right ||
                ((AtlasPage.IsVisible || ReplayPage.IsVisible || DebugMenu.IsVisible || ControlsMenu.IsVisible) && e.Key is Key.Up or Key.Down))
                Navigate(e.Key);
        }
    }

    private void Navigate(Key key)
    {
        if (playing) return;
        var previous = Keyboard.FocusedElement;
        NavigateCore(key);
        if ((key is Key.Up or Key.Down) && previous != Keyboard.FocusedElement)
            sounds.Move();
    }

    private void NavigateCore(Key key)
    {
        if (MenuNotice.IsVisible)
        {
            if (key is Key.Escape or Key.Enter or Key.Space) DismissNotice(this,new());
            return;
        }
        if (SeedPage.IsVisible) { NavigateSeed(key); return; }
        if (ReplayPage.IsVisible) { NavigateReplays(key); return; }
        if (AtlasPage.IsVisible) { NavigateAtlas(key); return; }
        if (GamePicker.IsVisible && key is Key.PageUp or Key.PageDown)
        {
            StepGame(key == Key.PageDown);
            return;
        }
        if (GamePicker.IsKeyboardFocusWithin)
        {
            if (key is Key.Left or Key.Right) { StepTab(key == Key.Right); return; }
            if (key is Key.Enter or Key.Space && Keyboard.FocusedElement is Button tab)
            {
                tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return;
            }
            if (key is Key.Down or Key.Up)
            {
                if (Setup.IsVisible) (SetupRetry.IsVisible ? SetupRetry : SetupBrowse).Focus();
                else if (key == Key.Down && Jak2Editions.IsVisible) SelectedJak2Choice.Focus();
                else (key == Key.Down ? Play : Settings).Focus();
                return;
            }
        }
        if (Setup.IsVisible && GamePicker.IsVisible && key == Key.Up)
        {
            SelectedTab.Focus();
            return;
        }
        if (Setup.IsVisible)
        {
            NavigateSetup(key);
            return;
        }
        if (Collection.IsVisible)
        {
            NavigateTrophies(key);
            return;
        }
        if (DebugMenu.IsVisible)
        {
            NavigateDebug(key);
            return;
        }
        if (ControlsMenu.IsVisible)
        {
            NavigateControls(key);
            return;
        }
        if (key is Key.Enter or Key.Space && Keyboard.FocusedElement is Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }
        if (Options.IsVisible)
        {
            NavigateOptions(key);
            return;
        }
        Button[] pages = [Settings, ControlsButton, AtlasButton, Trophies, DebugMode];
        int page = Array.FindIndex(pages, button => button.IsFocused);
        switch (key)
        {
            case Key.Left:
            case Key.Right:
                if (PrimaryActions.IsKeyboardFocusWithin)
                {
                    Button[] actions = [Play, ReplayButton, SeedButton];
                    int current = Array.FindIndex(actions, button => button.IsFocused);
                    actions[(current + (key == Key.Left ? 2 : 1)) % actions.Length].Focus();
                    sounds.Move();
                    break;
                }
                if (page >= 0)
                {
                    var target = pages[Math.Clamp(page + (key == Key.Left ? -1 : 1), 0, pages.Length - 1)];
                    if (!target.IsFocused) sounds.Move();
                    target.Focus();
                    break;
                }
                if (Jak2Editions.IsVisible)
                {
                    (key == Key.Left ? Jak2Original : Jak2Reimagined).Focus();
                    break;
                }
                if (sequel || (GamePicker.IsVisible && key == Key.Right && Reimagined.IsChecked == true))
                {
                    StepGame(key == Key.Right);
                    break;
                }
                var choice = key == Key.Left ? Faithful : Reimagined;
                if (!choice.IsEnabled) break;
                choice.IsChecked = true;
                choice.Focus();
                break;
            case Key.Up:
                if (page >= 0) Play.Focus();
                else if (Jak2Editions.IsVisible && !Jak2Editions.IsKeyboardFocusWithin) SelectedJak2Choice.Focus();
                else if (GamePicker.IsVisible && (sequel || Faithful.IsFocused || Reimagined.IsFocused))
                    SelectedTab.Focus();
                else (Selected == Edition.Faithful ? Faithful : Reimagined).Focus();
                break;
            case Key.Down:
                if (PrimaryActions.IsKeyboardFocusWithin)
                    (Play.IsFocused ? Settings : SeedButton.IsFocused ? Trophies : AtlasButton).Focus();
                else if (page >= 0 && sequel) SelectedTab.Focus();
                else if (page >= 0) (Selected == Edition.Faithful ? Faithful : Reimagined).Focus();
                else Play.Focus();
                break;
            case Key.F1: OpenSettings(this, new()); break;
            case Key.F2: OpenTrophies(this, new()); break;
            case Key.F3: OpenDebug(this, new()); break;
            case Key.F4: OpenControls(this, new()); break;
            case Key.F5: OpenAtlas(this, new()); break;
            case Key.F6: OpenReplays(this, new()); break;
            case Key.F7: OpenSeed(this, new()); break;
            case Key.Escape: Close(); break;
            case Key.Space:
            case Key.Enter: PlayGame(this, new()); break;
        }
    }

    private void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Quit(object sender, RoutedEventArgs e) => Close();
}
