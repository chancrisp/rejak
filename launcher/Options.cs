using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;


namespace ReJak.Launcher;

public partial class MainWindow
{
    private readonly List<(Grid Row, MenuText Value)> rows = [];
    private EditionSettings draft = null!;

    private void BuildOptions()
    {
        string[] labels = ["Frame rate", "Anti aliasing", "VSync", "Stick deadzone",
                           "Smooth movement", "Camera X", "Camera distance", "Subtitles"];
        foreach (string label in labels)
        {
            int index = rows.Count;
            var grid = new Grid { Height = 50, Focusable = true, Background = Brushes.Transparent };
            KeyboardNavigation.SetIsTabStop(grid, true);
            AutomationProperties.SetName(grid, label);
            var text = new MenuText
            {
                Text = label, Height = 34, Width = 416, AlignLeft = true, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16,0,0,0)
            };
            var value = new MenuText
            {
                Height = 34, Width = 192,
                VerticalAlignment = VerticalAlignment.Center
            };
            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button Arrow(int direction)
            {
                var arrow = new Button
                {
                    Content = direction < 0 ? "◀" : "▶", Width = 48, Height = 48,
                    FontSize = 17, Focusable = false, IsTabStop = false
                };
                AutomationProperties.SetName(arrow, (direction < 0 ? "Previous " : "Next ") + label);
                arrow.Click += (_, _) => { grid.Focus(); Change(index, direction); };
                return arrow;
            }
            void Highlight()
            {
                bool active = grid.IsKeyboardFocused;
                text.Lit = value.Lit = active;
            }
            grid.GotKeyboardFocus += (_, _) => Highlight();
            grid.LostKeyboardFocus += (_, _) => Highlight();
            grid.MouseLeftButtonDown += (_, _) => grid.Focus();
            Highlight();
            controls.Children.Add(Arrow(-1));
            controls.Children.Add(value);
            controls.Children.Add(Arrow(1));
            grid.Children.Add(text);
            grid.Children.Add(controls);
            rows.Add((grid, value));
            Rows.Children.Add(grid);
        }
    }

    private static int Cycle(int value, int step, params int[] choices)
    {
        int index = Array.IndexOf(choices, value);
        if (index < 0) return step > 0 ? choices[0] : choices[^1];
        return choices[(index + choices.Length + step) % choices.Length];
    }

    private void Change(int index, int step)
    {
        var previous = draft;
        draft = index switch
        {
            0 => draft with { Fps = Cycle(draft.Fps, step, 60, 100, 120, 150) },
            1 => draft with { Msaa = Cycle(draft.Msaa, step, 1, 2, 4, 8) },
            2 => draft with { VSync = !draft.VSync },
            3 => draft with { Deadzone = Math.Clamp(MathF.Round(draft.Deadzone + step * .01f, 2), 0, 1) },
            4 => draft with { SmoothMovement = !draft.SmoothMovement },
            5 => draft with { InvertCameraX = !draft.InvertCameraX },
            6 => draft with { CameraDistance = Cycle(draft.CameraDistance, step, 0, 1, 2) },
            7 => draft with { Subtitles = !draft.Subtitles },
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        if (draft != previous) sounds.Adjust();
        DisplayValues();
    }

    private void DisplayValues()
    {
        static string Toggle(bool on) => on ? "On" : "Off";
        string[] values = [$"{draft.Fps} FPS", draft.Msaa == 1 ? "Off" : $"{draft.Msaa}X MSAA",
                           Toggle(draft.VSync), FormattableString.Invariant($"{draft.Deadzone:0.##%}"),
                           Toggle(draft.SmoothMovement), draft.InvertCameraX ? "Original" : "Modern",
                           draft.CameraDistance switch { 1 => "Far", 2 => "Farther", _ => "Original" },
                           Toggle(draft.Subtitles)];
        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].Value.Text = values[i];
            AutomationProperties.SetHelpText(rows[i].Row, values[i]);
        }
    }

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        if (playing || !Home.IsVisible) return;
        try
        {
            CheckIdle();
            draft = store.Read(Selected);
            EditionTitle.Text = $"{Selected} settings";
            DisplayValues();
            Home.Visibility = Visibility.Collapsed;
            Options.Visibility = Visibility.Visible;
            rows[0].Row.Focus();
            sounds.Confirm();
        }
        catch (Exception error) { Report(error); }
    }

    private void CancelSettings(object sender, RoutedEventArgs e)
    {
        sounds.Back();
        CloseSettings();
    }

    private void CloseSettings()
    {
        Options.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        Play.Focus();
    }

    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        try
        {
            CheckIdle();
            store.Save(Selected, draft);
            sounds.Confirm();
            CloseSettings();
        }
        catch (Exception error) { Report(error); }
    }

    private void NavigateOptions(Key key)
    {
        int index = rows.FindIndex(r => r.Row.IsFocused);
        switch (key)
        {
            case Key.Enter:
            case Key.Space: SaveSettings(this, new()); break;
            case Key.F1:
            case Key.Escape: CancelSettings(this, new()); break;
            case Key.Down:
                if (index == rows.Count - 1) Save.Focus();
                else rows[index + 1].Row.Focus();
                break;
            case Key.Up:
                if (index == 0) Save.Focus();
                else rows[index < 0 ? rows.Count - 1 : index - 1].Row.Focus();
                break;
            case Key.Left:
            case Key.Right:
                if (index < 0) (key == Key.Left ? Cancel : Save).Focus();
                else Change(index, key == Key.Left ? -1 : 1);
                break;
        }
    }
}
