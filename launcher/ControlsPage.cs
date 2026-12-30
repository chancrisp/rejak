using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ReJak.Launcher;

// Shows and changes the keys, mouse buttons and controller buttons the game reads from the profile.
public partial class MainWindow
{
    private const double ControlRowHeight = 37;
    private static readonly double[] ControlColumns = [330, 250, 190, 200];

    private readonly List<(GameAction Action, MenuText Label, FrameworkElement[] Cells)> controlRows = [];
    private Controls controls = null!;
    private EditionSettings mouse = null!, savedMouse = null!;
    private ControllerListener? listener;
    private (int Row, Device Device, long Since)? waiting;
    private long ignorePadUntil;

    [DllImport("user32.dll")]
    private static extern int MapVirtualKeyW(int code, int kind);

    private void OpenControls(object sender, RoutedEventArgs e)
    {
        if (playing || !Home.IsVisible) return;
        try
        {
            CheckIdle();
            mouse = savedMouse = store.Read(Selected);
            controls = store.ReadControls(Selected);
        }
        catch (Exception error) { Report(error); return; }
        ControlsTitle.Text = $"{EditionName} controls";
        BuildControlRows();
        listener = ControllerListener.Start(installation, section);
        if (listener is { } started)
        {
            started.Connections += () => Dispatcher.BeginInvoke(() => { if (listener == started) ShowControls(); });
            started.Pressed += (code, trigger) => Dispatcher.BeginInvoke(() => { if (listener == started) PadPressed(code, trigger); });
            started.Listen();
        }
        Home.Visibility = Visibility.Collapsed;
        ControlsMenu.Visibility = Visibility.Visible;
        ControlsScroll.ScrollToTop();
        ShowControls();
        UpdateLayout();
        controlRows[0].Cells[0].Focus();
        sounds.Confirm();
    }

    private void BuildControlRows()
    {
        controlRows.Clear();
        ControlRows.Children.Clear();
        foreach (var action in controls.Actions)
        {
            int row = controlRows.Count;
            var line = new Grid { Height = ControlRowHeight };
            foreach (var width in ControlColumns)
                line.ColumnDefinitions.Add(new() { Width = new(width) });
            var label = new MenuText { Text = action.Name, AlignLeft = true, Height = 30, Margin = new(16, 0, 8, 0) };
            line.Children.Add(label);
            var cells = new FrameworkElement[3];
            foreach (var device in Enum.GetValues<Device>())
            {
                FrameworkElement cell;
                if (Controls.CanAssign(action, device))
                {
                    var button = new Button { Style = (Style)FindResource("MenuButton"), Padding = new(6, 4, 6, 3) };
                    button.Click += (_, _) => { button.Focus(); WaitFor(row, device); };
                    button.GotKeyboardFocus += (_, _) => { label.Lit = true; button.BringIntoView(); };
                    button.LostKeyboardFocus += (_, _) => label.Lit = false;
                    cell = button;
                }
                else cell = new MenuText { Height = 26, Opacity = .72, Margin = new(6, 0, 6, 0) };
                Grid.SetColumn(cell, 1 + (int)device);
                line.Children.Add(cell);
                cells[(int)device] = cell;
            }
            controlRows.Add((action, label, cells));
            ControlRows.Children.Add(line);
        }
    }

    private int MouseSpeed => (int)Math.Round(mouse.MouseX / EditionSettings.MouseXSpeed * 100);

    private bool MouseLooks => mouse is { Mouse: true, MouseCamera: true };

    private void ShowControls()
    {
        for (int row = 0; row < controlRows.Count; row++)
        {
            var (action, _, cells) = controlRows[row];
            foreach (var device in Enum.GetValues<Device>())
            {
                bool asking = waiting is { } wait && wait.Row == row && wait.Device == device;
                var text = !asking ? CellText(action, device) : device == Device.Mouse ? "Click" : "Press";
                var cell = cells[(int)device];
                if (cell is Button button) button.Content = text;
                else ((MenuText)cell).Text = text;
                AutomationProperties.SetName(cell, $"{action.Name}, {device}");
                AutomationProperties.SetHelpText(cell, text);
            }
        }
        MouseCameraValue.Text = MouseLooks ? "On" : "Off";
        MouseSpeedValue.Text = $"{MouseSpeed}%";
        MouseSpeedRow.Opacity = MouseLooks ? 1 : .5;
        AutomationProperties.SetHelpText(MouseCameraRow, MouseCameraValue.Text);
        AutomationProperties.SetHelpText(MouseSpeedRow, MouseSpeedValue.Text);
        ControlsHint.Text = waiting switch
        {
            null => "Enter to change / Delete to clear",
            { Device: Device.Keyboard } => "Press a key / Esc to cancel",
            { Device: Device.Mouse } => "Click a mouse button / Esc to cancel",
            _ when listener?.Connected == true => "Press a controller button / Esc to cancel",
            _ => "Connect a controller / Esc to cancel",
        };
    }

    private string CellText(GameAction action, Device device)
    {
        if (Controls.CanAssign(action, device))
        {
            var binding = controls.Describe(action, device, listener?.Family ?? "xbox");
            if (binding is null) return "-";
            if (Selected == Edition.Jak3 && device == Device.Keyboard &&
                Controls.Jak3DrivingAction(action) is { } driving)
                return $"{binding} / {driving}";
            return binding;
        }
        if (device == Device.Controller)
            return action.Name.StartsWith("Move", StringComparison.Ordinal) ? "Left stick" : "Right stick";
        return MouseLooks && action.Name.StartsWith("Camera", StringComparison.Ordinal) ? "Mouse" : "";
    }

    private void WaitFor(int row, Device device)
    {
        waiting = (row, device, Environment.TickCount64);
        sounds.Adjust();
        ShowControls();
    }

    private void StopWaiting()
    {
        waiting = null;
        // The press that was just assigned is still held, so it mustn't also move around the menu.
        ignorePadUntil = Environment.TickCount64 + 300;
        ShowControls();
    }

    private void AssignInput(int code, bool trigger = false)
    {
        var (row, device, _) = waiting!.Value;
        controls.Assign(controls.Actions[row], device, code, trigger);
        if (device == Device.Mouse) mouse = mouse with { Mouse = true };
        sounds.Confirm();
        StopWaiting();
    }

    private void CaptureKey(KeyEventArgs e)
    {
        e.Handled = true;
        if (e.IsRepeat) return;
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            var plain => plain,
        };
        if (key == Key.Escape)
        {
            sounds.Back();
            StopWaiting();
        }
        else if (waiting is { Device: Device.Keyboard })
        {
            const int toCharacter = 2;
            var code = Keys.FromVirtualKey(KeyInterop.VirtualKeyFromKey(key), virtualKey => MapVirtualKeyW(virtualKey, toCharacter));
            if (code == Keys.Screenshot) ControlsHint.Text = "F2 takes screenshots / Press another key";
            else if (code is { } usable) AssignInput(usable);
            else ControlsHint.Text = "The game can't use that key / Press another key";
        }
    }

    private void CaptureClick(object sender, MouseButtonEventArgs e)
    {
        if (waiting is not { } wait) return;
        e.Handled = true;
        if (wait.Device == Device.Mouse)
            AssignInput(e.ChangedButton switch
            {
                MouseButton.Left => 1, MouseButton.Middle => 2, MouseButton.Right => 3, MouseButton.XButton1 => 4, _ => 5,
            });
        else StopWaiting();
    }

    private void PadPressed(int code, bool trigger)
    {
        const int guide = 5; // Windows opens the Game Bar with it.
        // The press that picked the row can arrive just after it did.
        if (waiting is { Device: Device.Controller } wait && Environment.TickCount64 - wait.Since > 250 && (trigger || code != guide))
            AssignInput(code, trigger);
        else ShowControls();
    }

    /// <summary>True when a controller press belongs to the assignment instead of the menu.</summary>
    private bool IgnorePad(Key key)
    {
        if (waiting is { Device: not Device.Controller } && key == Key.Escape) StopWaiting();
        return waiting is not null || Environment.TickCount64 < ignorePadUntil;
    }

    private void ChangeMouse(FrameworkElement row, int step)
    {
        if (row == MouseCameraRow)
        {
            mouse = MouseLooks ? mouse with { MouseCamera = false } : mouse with { Mouse = true, MouseCamera = true };
        }
        else
        {
            int speed = Math.Clamp((step < 0 ? (MouseSpeed + 9) / 10 - 1 : MouseSpeed / 10 + 1) * 10, 10, 300);
            mouse = mouse with
            {
                MouseX = EditionSettings.MouseXSpeed * speed / 100,
                MouseY = MathF.CopySign(EditionSettings.MouseYSpeed * speed / 100, mouse.MouseY),
            };
        }
        sounds.Adjust();
        ShowControls();
    }

    private void MouseArrow(object sender, RoutedEventArgs e)
    {
        var row = sender == LessMouse || sender == MoreMouse ? MouseSpeedRow : MouseCameraRow;
        row.Focus();
        ChangeMouse(row, sender == LessMouse ? -1 : 1);
    }

    private void FocusMouseRow(object sender, MouseButtonEventArgs e) => ((FrameworkElement)sender).Focus();

    private void LightMouseRow(object sender, KeyboardFocusChangedEventArgs e)
    {
        MouseCameraLabel.Lit = MouseCameraValue.Lit = MouseCameraRow.IsKeyboardFocused;
        MouseSpeedLabel.Lit = MouseSpeedValue.Lit = MouseSpeedRow.IsKeyboardFocused;
    }

    private void ResetControls(object sender, RoutedEventArgs e)
    {
        controls.Reset();
        mouse = mouse with
        {
            Mouse = true, MouseCamera = true, MouseX = EditionSettings.MouseXSpeed, MouseY = EditionSettings.MouseYSpeed,
        };
        sounds.Adjust();
        ShowControls();
    }

    private void SaveControls(object sender, RoutedEventArgs e)
    {
        try
        {
            CheckIdle();
            store.SaveControls(Selected, controls);
            if (mouse != savedMouse) store.Save(Selected, mouse);
            sounds.Confirm();
            CloseControls();
        }
        catch (Exception error) { Report(error); }
    }

    private void CancelControls(object sender, RoutedEventArgs e)
    {
        sounds.Back();
        CloseControls();
    }

    private void CloseControls()
    {
        waiting = null;
        listener?.Dispose();
        listener = null;
        ControlsMenu.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        ControlsButton.Focus();
    }

    private void NavigateControls(Key key)
    {
        var focus = Keyboard.FocusedElement as FrameworkElement;
        int row = controlRows.FindIndex(line => line.Cells.Contains(focus));
        int column = row < 0 ? 0 : Array.IndexOf(controlRows[row].Cells, focus);
        Button[] buttons = [ControlsCancel, ControlsReset, ControlsSave];
        FrameworkElement[] below = [MouseCameraRow, MouseSpeedRow, ControlsSave];
        int under = focus is Button pressed && buttons.Contains(pressed) ? 2 : Array.IndexOf(below, focus);
        switch (key)
        {
            case Key.Escape:
            case Key.F4: CancelControls(this, new()); break;
            case Key.Enter:
            case Key.Space:
                if (row >= 0) WaitFor(row, (Device)column);
                else if (focus is Button button && buttons.Contains(button)) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else if (under is 0 or 1) ChangeMouse(below[under], 1);
                break;
            case Key.Delete:
            case Key.Back:
                if (row < 0) break;
                controls.Clear(controls.Actions[row], (Device)column);
                sounds.Adjust();
                ShowControls();
                break;
            case Key.Up:
            case Key.Down:
                int at = (row >= 0 ? row : controlRows.Count + Math.Max(under, 0)) + (key == Key.Up ? -1 : 1);
                int count = controlRows.Count + below.Length;
                at = (at + count) % count;
                if (at >= controlRows.Count) below[at - controlRows.Count].Focus();
                // Directions only have a key, so the other columns fall back to it.
                else (controlRows[at].Cells[column] is Button cell ? cell : controlRows[at].Cells[0]).Focus();
                break;
            case Key.Left:
            case Key.Right:
                int step = key == Key.Left ? -1 : 1;
                if (under is 0 or 1) ChangeMouse(below[under], step);
                else if (row < 0)
                {
                    buttons[Math.Clamp(Array.IndexOf(buttons, focus) + step, 0, buttons.Length - 1)].Focus();
                    if (Keyboard.FocusedElement != focus) sounds.Move();
                }
                else if (column + step is >= 0 and < 3 && controlRows[row].Cells[column + step] is Button next)
                {
                    next.Focus();
                    sounds.Move();
                }
                break;
        }
    }
}
