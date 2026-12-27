using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
        DebugLevels.ItemsSource ??= DebugCheckpoints.Levels;
        FocusRow(DebugLevels, Math.Max(0, DebugLevels.SelectedIndex));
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
        await RunGame(() => store.PrepareDebug(spot.Id), edition: null);
        if (IsLoaded && !Dispatcher.HasShutdownStarted) DebugLaunch.Focus();
    }

    private static void FocusRow(ListBox list, int index)
    {
        list.SelectedIndex = index;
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
        // Choosing a level also resets the spot, and that already made its own sound.
        if (DebugSpots.IsKeyboardFocusWithin && Mouse.LeftButton == MouseButtonState.Pressed) sounds.Move();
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
