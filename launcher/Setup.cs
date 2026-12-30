using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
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
    private GameSetup CurrentSetup => new(installation, section);
    private string DiscPrompt => $"Choose your {section.Label()} ISO";
    private CancellationTokenSource? importing;
    private bool closing;

    private bool NeedsJak3Setup()
    {
        if (section != GameTitle.Jak3 || CurrentSetup.Need() == SetupNeed.Nothing) return false;
        DebugMenu.Visibility = Visibility.Collapsed;
        ReplayPage.Visibility = Visibility.Collapsed;
        StartSetup(launching: true);
        return true;
    }

    // Let the player configure Jak 3 and browse checkpoints before choosing a disc.
    private void StartSetup(bool launching = false)
    {
        var need = !launching && section == GameTitle.Jak3 ? SetupNeed.Nothing : CurrentSetup.Need();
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

    private void AskForDisc(string? problem = null, string advice = "")
    {
        bool canRetry = CurrentSetup.Need() == SetupNeed.Rebuild;
        bool copied = section != GameTitle.Jak1 && canRetry;
        if (copied && (problem is null || problem == DiscPrompt)) problem = $"Build {section.Label()} from your saved disc";
        problem ??= DiscPrompt;
        SetupTitle.Text = problem;
        AutomationProperties.SetName(SetupBrowse, $"Browse for your {section.Label()} ISO");
        SetupAdvice.Text = advice;
        SetupAdvice.Visibility = advice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SetupMeter.Visibility = SetupCancel.Visibility = Visibility.Collapsed;
        SetupBack.Visibility = section == GameTitle.Jak3 ? Visibility.Visible : Visibility.Collapsed;
        SetupBrowse.Visibility = copied ? Visibility.Collapsed : Visibility.Visible;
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
            SetupStage.Maps => "Preparing maps and menus",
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
            Title = DiscPrompt,
            Filter = "PS2 disc image (*.iso)|*.iso",
        };
        if (choose.ShowDialog(this) == true) Import(choose.FileName);
    }

    private void RetrySetup(object sender, RoutedEventArgs e)
    {
        sounds.Confirm();
        Import(null);
    }

    private void BackFromSetup(object sender, RoutedEventArgs e)
    {
        if (importing is not null) return;
        Setup.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        Play.Focus();
        sounds.Back();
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
        UpdateGamePicker();
        SetupBack.Visibility = SetupAdvice.Visibility = SetupBrowse.Visibility = SetupRetry.Visibility = Visibility.Collapsed;
        SetupMeter.Visibility = SetupCancel.Visibility = Visibility.Visible;
        SetupCancel.IsEnabled = true;
        ShowProgress(iso is null ? SetupStage.Levels : SetupStage.Disc, 0);
        Setup.UpdateLayout();
        SetupCancel.Focus();
        string? problem = null, advice = null;
        try
        {
            CheckIdle();
            await CurrentSetup.Run(iso, (stage, fraction) =>
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowProgress(stage, fraction)), cancel.Token);
        }
        catch (OperationCanceledException)
        {
            problem = DiscPrompt;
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
            UpdateGamePicker();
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
            if (part is MenuText or MenuArt) ((UIElement)part).InvalidateVisual();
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
        var choices = new[] { SetupRetry, SetupBrowse, SetupBack, SetupCancel }.Where(button => button.IsVisible).ToArray();
        int at = Array.FindIndex(choices, button => button.IsFocused);
        switch (key)
        {
            case Key.Escape when importing is not null:
                CancelSetup(this, new());
                break;
            case Key.Escape when SetupBack.IsVisible:
                BackFromSetup(this, new());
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
