using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace ReJak.Launcher;

// The first screen in a new download. It stays away once the game files are in place.
public partial class MainWindow
{
    private readonly GameSetup setup;
    private CancellationTokenSource? importing;
    private bool closing;

    private void StartSetup()
    {
        var need = setup.Need();
        if (need == SetupNeed.Nothing)
        {
            Play.Focus();
            return;
        }
        Home.Visibility = Visibility.Collapsed;
        Setup.Visibility = Visibility.Visible;
        AskForDisc();
        // The disc is already here, after an update or an interrupted setup. There is nothing to choose.
        if (need == SetupNeed.Rebuild) Import(null);
    }

    private void AskForDisc(string problem = "Choose your Jak 1 ISO", string advice = "")
    {
        bool canRetry = setup.Need() == SetupNeed.Rebuild;
        SetupTitle.Text = problem;
        SetupAdvice.Text = advice;
        SetupAdvice.Visibility = advice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SetupMeter.Visibility = SetupCancel.Visibility = Visibility.Collapsed;
        SetupBrowse.Visibility = Visibility.Visible;
        SetupRetry.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
        TaskbarStatus.ProgressState = TaskbarItemProgressState.None;
        var next = canRetry ? SetupRetry : SetupBrowse;
        AutomationProperties.SetHelpText(next, advice.Length > 0 ? $"{problem}. {advice}." : "");
        Setup.UpdateLayout(); // A button that was just shown can't take focus before this.
        next.Focus();
    }

    private void ShowProgress(SetupStage stage, double fraction)
    {
        if (importing is null) return; // A late report from an import that has ended.
        SetupTitle.Text = stage switch
        {
            SetupStage.Disc => "Copying the disc",
            SetupStage.Levels => "Reading the levels",
            _ => "Building the game",
        };
        SetupPercent.Text = $"{(int)(fraction * 100)}%";
        TaskbarStatus.ProgressState = TaskbarItemProgressState.Normal;
        TaskbarStatus.ProgressValue = fraction;
        if (SystemParameters.ClientAreaAnimation && fraction > SetupBar.Value)
            SetupBar.BeginAnimation(RangeBase.ValueProperty, new DoubleAnimation(fraction, TimeSpan.FromMilliseconds(350)));
        else
        {
            SetupBar.BeginAnimation(RangeBase.ValueProperty, null);
            SetupBar.Value = fraction;
        }
    }

    private void BrowseForDisc(object sender, RoutedEventArgs e)
    {
        if (importing is not null) return;
        sounds.Confirm();
        var choose = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose your Jak 1 ISO",
            Filter = "PS2 disc image (*.iso)|*.iso",
        };
        if (choose.ShowDialog(this) == true) Import(choose.FileName);
    }

    private void RetrySetup(object sender, RoutedEventArgs e)
    {
        sounds.Confirm();
        Import(null);
    }

    private void CancelSetup(object sender, RoutedEventArgs e)
    {
        if (importing is null) return;
        sounds.Back();
        SetupCancel.IsEnabled = false;
        importing.Cancel();
    }

    internal async void Import(string? iso)
    {
        if (importing is not null) return;
        using var cancel = new CancellationTokenSource();
        importing = cancel;
        SetupAdvice.Visibility = SetupBrowse.Visibility = SetupRetry.Visibility = Visibility.Collapsed;
        SetupMeter.Visibility = SetupCancel.Visibility = Visibility.Visible;
        SetupCancel.IsEnabled = true;
        ShowProgress(iso is null ? SetupStage.Levels : SetupStage.Disc, 0);
        Setup.UpdateLayout();
        SetupCancel.Focus();
        string? problem = null, advice = null;
        try
        {
            CheckIdle();
            await setup.Run(iso, (stage, fraction) =>
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowProgress(stage, fraction)), cancel.Token);
        }
        catch (OperationCanceledException)
        {
            problem = "Choose your Jak 1 ISO";
        }
        catch (SetupException error)
        {
            (problem, advice) = (error.Problem, error.Advice);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
            (problem, advice) = ("Setup couldn't finish", "Close any other ReJak windows and try again");
        }
        finally
        {
            importing = null;
        }

        if (closing) Close();
        else if (problem is null) FinishImport();
        else
        {
            if (advice is not null) sounds.Back();
            AskForDisc(problem, advice ?? "");
        }
    }

    // Swap in the lettering, frame and sounds that came from the disc.
    private void FinishImport()
    {
        MenuText.Load(installation.Art);
        LoadFrame();
        sounds.Dispose();
        sounds = new(installation.Art);
        Refresh(this);
        TaskbarStatus.ProgressState = TaskbarItemProgressState.None;
        Setup.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        Home.UpdateLayout();
        Play.Focus();
        sounds.Confirm();

        static void Refresh(DependencyObject part)
        {
            if (part is MenuText text) text.InvalidateVisual();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++) Refresh(VisualTreeHelper.GetChild(part, i));
        }
    }

    // Closing the window mid-import stops the importer and clears its half-copied disc first.
    private void FinishSetup(object? sender, CancelEventArgs e)
    {
        if (importing is null) return;
        e.Cancel = true;
        closing = true;
        Hide();
        importing.Cancel();
    }

    private void NavigateSetup(Key key)
    {
        var choices = new[] { SetupRetry, SetupBrowse, SetupCancel }.Where(button => button.IsVisible).ToArray();
        int at = Array.FindIndex(choices, button => button.IsFocused);
        switch (key)
        {
            case Key.Escape when importing is not null:
                CancelSetup(this, new());
                break;
            case Key.Escape:
                Close();
                break;
            case Key.Enter or Key.Space when at >= 0:
                choices[at].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                break;
            case Key.Left or Key.Up or Key.Right or Key.Down:
                int next = Math.Clamp(at + (key is Key.Left or Key.Up ? -1 : 1), 0, choices.Length - 1);
                if (next == at) break;
                choices[next].Focus();
                if (key is Key.Left or Key.Right) sounds.Move(); // Navigate already plays this for up and down.
                break;
        }
    }
}
