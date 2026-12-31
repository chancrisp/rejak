using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

public partial class MainWindow
{
    private readonly List<(FrameworkElement Row, MenuText Value)> rows = [];
    private EditionSettings draft = null!;

    private void BuildOptions()
    {
        string[] labels = ["PS2 look", "Frame rate", "Anti aliasing", "VSync", "Stick deadzone",
                           "Smooth movement", "Camera X", "Camera distance", "Subtitles", "Extra checkpoints"];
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
            var stepper = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button Arrow(int direction)
            {
                var arrow = new Button
                {
                    Content = direction < 0 ? "◀" : "▶", Width = 48, Height = 48,
                    Style = (Style)FindResource("MenuButton"), Padding = new Thickness(5),
                    Focusable = false, IsTabStop = false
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
            stepper.Children.Add(Arrow(-1));
            stepper.Children.Add(value);
            stepper.Children.Add(Arrow(1));
            grid.Children.Add(text);
            grid.Children.Add(stepper);
            rows.Add((grid, value));
            Rows.Children.Add(grid);
        }

        rows.Add((Saturation, SaturationValue));
        SaturationRow.PreviewMouseLeftButtonDown += (_, _) => Saturation.Focus();
        Saturation.GotKeyboardFocus += (_, _) => ShowColorPreview(true);
        Saturation.LostKeyboardFocus += (_, _) => ShowColorPreview(false);
        Saturation.SizeChanged += (_, _) =>
        {
            // Track travel excludes half the thumb at each end, as does the marker canvas.
            var rail = (Canvas)Ps2Mark.Parent;
            Canvas.SetLeft(Ps2Mark, (Saturation.ActualWidth - rail.Margin.Left - rail.Margin.Right)
                * EditionSettings.Ps2Saturation / 100 - Ps2Mark.Width / 2);
        };
        AutomationProperties.SetHelpText(Ps2Mark, $"{EditionSettings.Ps2Saturation}%");
        Saturation.ValueChanged += (_, _) =>
        {
            int percent = (int)Math.Round(Saturation.Value);
            if (percent == draft.Saturation) return;
            draft = draft with { Saturation = percent };
            if (!Saturation.IsMouseCaptureWithin || percent == EditionSettings.Ps2Saturation)
                sounds.Adjust();
            DisplayValues();
        };
    }

    private void StepColor(object sender, RoutedEventArgs e) => AdjustColor(sender == LessColor ? -1 : 1);

    private void ChoosePs2Color(object sender, RoutedEventArgs e) =>
        Saturation.Value = EditionSettings.Ps2Saturation;

    private void AdjustColor(int step)
    {
        // Return to five-point stops after dragging to an intermediate value.
        int current = draft.Saturation;
        int next = step < 0 ? ((current + 4) / 5 - 1) * 5 : (current / 5 + 1) * 5;
        Saturation.Value = Math.Clamp(next, 0, 100);
    }

    private void ShowColorPreview(bool active)
    {
        SaturationLabel.Lit = SaturationValue.Lit = active;
        Saturation.Foreground = active ? Brushes.GreenYellow : Brushes.Gold;
        if (active && MutedScenery.Source is null && Scenery.Source is BitmapSource source)
        {
            // Match the game shader once. Dragging only changes the opacity of this layer.
            var image = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
            int stride = image.PixelWidth * 4;
            var pixels = new byte[stride * image.PixelHeight];
            image.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int luma = 114 * pixels[i] + 587 * pixels[i + 1] + 299 * pixels[i + 2];
                pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)((luma + 500) / 1000);
            }
            var gray = BitmapSource.Create(image.PixelWidth, image.PixelHeight, image.DpiX, image.DpiY,
                PixelFormats.Bgr32, null, pixels, stride);
            gray.Freeze();
            MutedScenery.Source = gray;
        }
        MutedScenery.Opacity = active ? 1 - draft.Saturation / 100.0 : 0;
    }

    private static int Cycle(int value, int step, params int[] choices)
    {
        int index = Array.IndexOf(choices, value);
        if (index < 0) return step > 0 ? choices[0] : choices[^1];
        return choices[(index + choices.Length + step) % choices.Length];
    }

    private void Change(int index, int step)
    {
        if (rows[index].Row == Saturation)
        {
            AdjustColor(step);
            return;
        }
        var previous = draft;
        draft = index switch
        {
            0 => draft with { Look = (Ps2Look)Cycle((int)draft.Look, step, 0, 1, 2) },
            1 => draft with { Fps = Cycle(draft.Fps, step, 60, 100, 120, 150) },
            2 => draft with { Msaa = Cycle(draft.Msaa, step, 1, 2, 4, 8) },
            3 => draft with { VSync = !draft.VSync },
            4 => draft with { Deadzone = Math.Clamp(MathF.Round(draft.Deadzone + step * .01f, 2), 0, 1) },
            5 => draft with { SmoothMovement = !draft.SmoothMovement },
            6 => draft with { InvertCameraX = !draft.InvertCameraX },
            7 => draft with { CameraDistance = Cycle(draft.CameraDistance, step, 0, 1, 2) },
            8 => draft with { Subtitles = !draft.Subtitles },
            9 => draft with { ExtraCheckpoints = !draft.ExtraCheckpoints },
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        if (draft != previous) sounds.Adjust();
        DisplayValues();
    }

    private void DisplayValues()
    {
        static string Toggle(bool on) => on ? "On" : "Off";
        bool ps2 = draft.Look != Ps2Look.Off;
        string[] values = [draft.Look switch { Ps2Look.Ps2 => "PS2", Ps2Look.Tv => "PS2 + TV", _ => "Off" },
                           $"{(ps2 ? Math.Min(draft.Fps, 60) : draft.Fps)} FPS", ps2 || draft.Msaa == 1 ? "Off" : $"{draft.Msaa}X MSAA",
                           Toggle(draft.VSync), FormattableString.Invariant($"{draft.Deadzone:0.##%}"),
                           Toggle(draft.SmoothMovement), draft.InvertCameraX ? "Original" : "Modern",
                           draft.CameraDistance switch { 1 => "Far", 2 => "Farther", _ => "Original" },
                           Toggle(draft.Subtitles), Toggle(draft.ExtraCheckpoints), $"{draft.Saturation}%"];
        // The PS2 look sets these two itself. The player's own values return when it is off.
        foreach (int index in new[] { 1, 2 })
        {
            rows[index].Row.IsEnabled = !ps2;
            rows[index].Row.Opacity = ps2 ? .45 : 1;
        }
        Saturation.Value = draft.Saturation;
        Ps2Label.Lit = draft.Saturation == EditionSettings.Ps2Saturation;
        ShowColorPreview(Saturation.IsKeyboardFocusWithin);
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
            rows[9].Row.Visibility = section == GameTitle.Jak2 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var entry in rows)
                if (entry.Row != Saturation) entry.Row.Height = section == GameTitle.Jak2 ? 40 : 44;
            EditionTitle.Text = $"{EditionName} settings";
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
        var visible = rows.Where(r => r.Row.IsVisible && r.Row.IsEnabled).ToList();
        int index = visible.FindIndex(r => r.Row.IsFocused);
        switch (key)
        {
            case Key.Enter:
            case Key.Space: SaveSettings(this, new()); break;
            case Key.F1:
            case Key.Escape: CancelSettings(this, new()); break;
            case Key.Down:
                if (index == visible.Count - 1) Save.Focus();
                else visible[index + 1].Row.Focus();
                break;
            case Key.Up:
                if (index == 0) Save.Focus();
                else visible[index < 0 ? visible.Count - 1 : index - 1].Row.Focus();
                break;
            case Key.Left:
            case Key.Right:
                if (index < 0) (key == Key.Left ? Cancel : Save).Focus();
                else Change(rows.IndexOf(visible[index]), key == Key.Left ? -1 : 1);
                break;
        }
    }
}
