using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ReJak.Launcher;

public partial class MainWindow
{
    private void OpenDebug(object sender, RoutedEventArgs e)
    {
        if (playing || !Home.IsVisible) return;
        Home.Visibility = Visibility.Collapsed;
        DebugMenu.Visibility = Visibility.Visible;
        // The last choice stays selected, so repeated tests start from the same place.
        DebugTitle.Text = sequel ? $"{EditionName} Debug Mode" : "Debug Mode";
        DebugLevels.ItemsSource = section switch
        {
            GameTitle.Jak3 => Jak3Checkpoints.Levels,
            GameTitle.Jak2 when Selected == Edition.Jak2Reimagined => Jak2Checkpoints.ReimaginedLevels,
            GameTitle.Jak2 => Jak2Checkpoints.Levels,
            _ => DebugCheckpoints.Levels,
        };
        foreach (var list in new[] { DebugLevels, DebugSpots })
        {
            if (sequel) list.Resources[typeof(ScrollBar)] = ControlsScroll.Resources[typeof(ScrollBar)];
            ScrollViewer.SetVerticalScrollBarVisibility(list, sequel ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        }
        FocusRow(DebugLevels, Math.Max(0, DebugLevels.SelectedIndex));
        ShowTrialInfo();
        sounds.Confirm();
    }

    private void CloseDebug(object sender, RoutedEventArgs e)
    {
        DebugMenu.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        DebugMode.Focus();
        sounds.Back();
    }

    private async void LaunchDebug(object sender, RoutedEventArgs e)
    {
        if (playing || !DebugMenu.IsVisible || DebugSpots.SelectedItem is not DebugCheckpoint spot) return;
        if (NeedsJak3Setup()) return;
        await RunGame(() => DebugCommand(spot), edition: null);
        if (IsLoaded && !Dispatcher.HasShutdownStarted)
        {
            ShowTrialInfo();
            DebugLaunch.Focus();
        }
    }

    private ProcessStartInfo DebugCommand(DebugCheckpoint spot) => section switch
    {
        GameTitle.Jak3 => store.PrepareJak3Debug(spot.Id),
        GameTitle.Jak2 => store.PrepareJak2Debug(spot.Id, reimagined: Selected == Edition.Jak2Reimagined,
            trial: ReferenceEquals(DebugLevels.SelectedItem, Jak2Checkpoints.TimeTrials)),
        _ => store.PrepareDebug(spot.Id),
    };

    private static void FocusRow(ListBox list, int index)
    {
        list.SelectedIndex = index;
        if (list.SelectedItem is not null) list.ScrollIntoView(list.SelectedItem);
        list.UpdateLayout(); // Rows for a newly shown level need their containers first.
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem item) item.Focus();
    }

    // Ctrl-click can clear a single-selection ListBox. There must always be a choice to launch.
    private static bool KeepSelection(ListBox list, SelectionChangedEventArgs e)
    {
        if (list.SelectedItem != null) return false;
        if (e.RemovedItems.Count == 1 && list.Items.Contains(e.RemovedItems[0])) list.SelectedItem = e.RemovedItems[0];
        return true;
    }

    private void ShowDebugLevel(object sender, SelectionChangedEventArgs e)
    {
        if (KeepSelection(DebugLevels, e)) return;
        var level = (DebugLevel)DebugLevels.SelectedItem;
        if (DebugSpots.ItemsSource != level.Spots)
        {
            DebugSpots.ItemsSource = level.Spots;
            DebugSpots.SelectedIndex = 0;
        }
        AutomationProperties.SetName(DebugSpots, $"{level.Name} checkpoints");
        if (e.RemovedItems.Count != 0 && Mouse.LeftButton == MouseButtonState.Pressed) sounds.Move();
    }

    private void ShowDebugSpot(object sender, SelectionChangedEventArgs e)
    {
        if (KeepSelection(DebugSpots, e)) return;
        var level = (DebugLevel)DebugLevels.SelectedItem;
        var spot = (DebugCheckpoint)DebugSpots.SelectedItem;
        AutomationProperties.SetName(DebugLaunch, $"Launch {level.Name}, {spot.Name}");
        ShowTrialInfo();
        // Choosing a level also resets the spot, and that already made its own sound.
        if (DebugSpots.IsKeyboardFocusWithin && Mouse.LeftButton == MouseButtonState.Pressed) sounds.Move();
    }

    private void ShowTrialInfo()
    {
        var course = Selected == Edition.Jak2Reimagined && ReferenceEquals(DebugLevels.SelectedItem, Jak2Checkpoints.TimeTrials)
            ? Jak2Checkpoints.Courses.FirstOrDefault(c => ReferenceEquals(c.Start, DebugSpots.SelectedItem))
            : null;
        TrialInfo.Visibility = TrialHints.Visibility = course is null ? Visibility.Collapsed : Visibility.Visible;
        DebugHints.Visibility = course is null ? Visibility.Visible : Visibility.Collapsed;
        if (course is null)
        {
            AutomationProperties.SetHelpText(DebugLaunch, "");
            return;
        }

        TrialGates.Text = $"{course.Gates} gates";
        TrialGold.Text = $"Gold  {Jak2Trial.Time(course.Gold)}";
        TrialBest.Text = "";
        if (course.ReadBest(store.Jak2DebugProfilePath) is { } best)
        {
            TrialBest.Text = $"Personal best  {Jak2Trial.Time(best)}";
            if (course.Medal(best) is { } medal) TrialBest.Text += $"  /  {medal}";
        }
        TrialBest.Visibility = TrialBest.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        TrialAction.Text = course.Id == 2 ? "Mount the Jet-Board before moving" : "Move to start the clock";
        TrialRetry.Text = "ReJak → Retry spot";
        try
        {
            var bindings = store.ReadTrialControls();
            string Buttons(string name)
            {
                var action = bindings.Actions.FirstOrDefault(a => a.Name == name);
                if (action is null) return "";
                var key = bindings.Describe(action, Device.Keyboard);
                var pad = bindings.Describe(action, Device.Controller, "playstation");
                return string.Join(" or ", new[] { key, pad }.Where(b => b is not null));
            }
            if (course.Id == 2 && Buttons("Jet-Board") is { Length: > 0 } board)
                TrialAction.Text = $"{board} for Jet-Board";
            if (Buttons("Look / Debug menu") is { Length: > 0 } menu)
                TrialRetry.Text = $"{menu} → ReJak → Retry spot";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
        }
        AutomationProperties.SetHelpText(DebugLaunch, string.Join(". ",
            new[] { TrialGates.Text, TrialGold.Text, TrialBest.Text, TrialAction.Text, TrialRetry.Text }.Where(s => s.Length > 0)));
    }

    private void NavigateDebug(Key key)
    {
        bool onSpots = DebugSpots.IsKeyboardFocusWithin;
        bool onButtons = DebugBack.IsFocused || DebugLaunch.IsFocused;
        int step = key == Key.Up ? -1 : 1;
        switch (key)
        {
            case Key.Escape or Key.F3:
            case Key.Enter or Key.Space when DebugBack.IsFocused:
                CloseDebug(this, new());
                break;
            case Key.Enter or Key.Space when DebugLaunch.IsFocused:
                LaunchDebug(this, new());
                break;
            // Choosing never starts the game. It moves on to the next choice, then to Launch.
            case Key.Enter or Key.Space:
                sounds.Confirm();
                if (onSpots) DebugLaunch.Focus();
                else FocusRow(DebugSpots, DebugSpots.SelectedIndex);
                break;
            case Key.Up or Key.Down when onButtons:
                FocusRow(DebugSpots, step < 0 ? DebugSpots.Items.Count - 1 : 0);
                break;
            case Key.Up or Key.Down when onSpots:
                int next = DebugSpots.SelectedIndex + step;
                if (next < 0 || next >= DebugSpots.Items.Count) DebugLaunch.Focus();
                else FocusRow(DebugSpots, next);
                break;
            case Key.Up or Key.Down:
                int count = DebugLevels.Items.Count;
                FocusRow(DebugLevels, (DebugLevels.SelectedIndex + step + count) % count);
                break;
            case Key.Left or Key.Right:
                var before = Keyboard.FocusedElement;
                if (onButtons) (key == Key.Left ? DebugBack : DebugLaunch).Focus();
                else if (key == Key.Left) FocusRow(DebugLevels, DebugLevels.SelectedIndex);
                else FocusRow(DebugSpots, DebugSpots.SelectedIndex);
                if (before != Keyboard.FocusedElement) sounds.Move();
                break;
        }
    }
}
