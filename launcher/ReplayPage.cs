using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

public partial class MainWindow
{
    ReplayChapter[] replayChapters = [];
    ReplayChoice[] bossFights = [];
    readonly Dictionary<Edition,int> lastReplay = [];
    int replayPage;
    bool bossesOnly;
    bool returnToJournal;
    string? replayImage;

    void OpenReplays(object sender, RoutedEventArgs args)
    {
        if (!playing && Home.IsVisible && installation.IsDownload && NeedsJak3Setup()) return;
        if (!playing && Home.IsVisible)
            ShowReplays(lastReplay.GetValueOrDefault(Selected),false);
    }

    void ShowReplays(int task, bool fromJournal)
    {
        try
        {
            var areas = AtlasIndex.Read(AtlasFolder, section, Selected == Edition.Reimagined);
            replayChapters = ReplayLibrary.Open(section,areas,GameJournal.Read(AtlasFolder));
            bossFights = replayChapters.SelectMany(c => c.Entries).Where(e => e.Boss).ToArray();
            returnToJournal = fromJournal;
            replayImage = null;
            ReplayEdition.Text = section == GameTitle.Jak1 ? "Jak 1 / " + EditionName : EditionName;
            ReplayNote.Text = section == GameTitle.Jak2 && store.Read(Selected).ExtraCheckpoints
                ? "Extra checkpoints on / Separate saves / Trophies off" : "Separate saves / Trophies off";
            ReplayBack.Width = PromptLabelWidth(section, "Back", ReplayBack.Height, 109);
            ReplayGo.Width = PromptLabelWidth(section, "Play", ReplayGo.Height, 135);
            bossesOnly = false;
            if (fromJournal) AtlasPage.Visibility = Visibility.Collapsed;
            else Home.Visibility = Visibility.Collapsed;
            ReplayPage.Visibility = Visibility.Visible;
            FocusReplayTask(task);
            sounds.Confirm();
        }
        catch (Exception error) when (AtlasError(error))
        {
            ReplayPage.Visibility = Visibility.Collapsed;
            if (fromJournal) AtlasPage.Visibility = Visibility.Visible;
            else Home.Visibility = Visibility.Visible;
            Report(error is FileNotFoundException or DirectoryNotFoundException
                ? new IOException($"Rebuild the {section.Label()} Atlas to restore the mission list.") : error);
        }
    }

    void FocusReplayTask(int task)
    {
        replayPage = Math.Max(0,Array.FindIndex(replayChapters,ch => ch.Entries.Any(e => e.Task == task)));
        SetReplayList(task);
    }

    void SetReplayList(int preferredTask = 0)
    {
        var group = replayChapters[replayPage];
        var entries = bossesOnly ? bossFights : group.Entries;
        ReplayHeading.Text = bossesOnly ? "Boss fights" : section == GameTitle.Jak1 ? "Replay" : "Mission replay";
        string filter = bossesOnly ? "All missions" : "Boss fights";
        ReplayFilter.Content = filter;
        ReplayFilter.Width = PromptLabelWidth(section, filter, ReplayFilter.Height, 222);
        ReplayPrevious.Visibility = ReplayNext.Visibility = bossesOnly ? Visibility.Hidden : Visibility.Visible;
        ReplayList.ItemsSource = entries;
        int index = Math.Max(0, Array.FindIndex(entries,m => m.Task == preferredTask));
        FocusReplayRow(index);
    }

    void FocusReplayRow(int index)
    {
        ReplayList.SelectedIndex = index;
        ReplayList.UpdateLayout();
        if (ReplayList.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem item)
            item.Focus();
        else ReplayList.Focus();
    }

    void ReplayPicked(object sender, SelectionChangedEventArgs args)
    {
        if (ReplayList.SelectedItem is not ReplayChoice choice || replayChapters.Length == 0) return;
        var chapter = replayChapters.First(c => c.Scene == choice.Scene);
        ReplayChapterTitle.Text = chapter.Title;
        ReplayNumber.Text = bossesOnly ? $"{ReplayList.SelectedIndex+1} / {bossFights.Length}"
            : $"{replayPage+1} / {replayChapters.Length}";
        lastReplay[Selected] = choice.Task;
        AutomationProperties.SetName(ReplayGo, $"Play {choice.Name}");
        if (replayImage == choice.Scene) return;
        replayImage = choice.Scene;
        var file = ReplayLibrary.SceneFile(installation.Art, section, choice.Scene);
        BitmapSource? scene = null;
        try
        {
            if (File.Exists(file))
            {
                using var stream = File.OpenRead(file);
                scene = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
                scene.Freeze();
            }
        }
        catch (Exception error) when (AtlasError(error))
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
        ReplayScene.SetScene(scene ?? Stage.TryFindResource("MenuScene") as BitmapSource,
            Path.GetExtension(file) == ".jpg" ? "map" : choice.Scene);
    }

    void PageReplays(object sender, RoutedEventArgs args) => StepReplayPage(sender == ReplayPrevious ? -1 : 1);

    void StepReplayPage(int step)
    {
        if (bossesOnly) MoveReplayRow(step);
        else
        {
            replayPage = (replayPage + replayChapters.Length + step) % replayChapters.Length;
            SetReplayList();
        }
        sounds.Move();
    }

    void MoveReplayRow(int step)
    {
        int i = ReplayList.SelectedIndex + step;
        if (i < 0 || i >= ReplayList.Items.Count)
        {
            if (!bossesOnly)
            {
                replayPage = (replayPage + replayChapters.Length + step) % replayChapters.Length;
                SetReplayList(step < 0 ? replayChapters[replayPage].Entries[^1].Task : 0);
            }
            else FocusReplayRow(i < 0 ? ReplayList.Items.Count-1 : 0);
        }
        else FocusReplayRow(i);
    }

    void WheelReplay(object sender, MouseWheelEventArgs args)
    {
        if (args.Delta == 0) return;
        args.Handled = true;
        int step = args.Delta > 0 ? -1 : 1;
        if (!ReplayList.IsMouseOver) StepReplayPage(step);
        else { MoveReplayRow(step); sounds.Move(); }
    }

    void ToggleBosses(object sender, RoutedEventArgs args)
    {
        bossesOnly = !bossesOnly;
        FocusReplayTask(lastReplay.GetValueOrDefault(Selected));
        sounds.Adjust();
    }

    void CloseReplays(object sender, RoutedEventArgs args)
    {
        ReplayPage.Visibility = Visibility.Collapsed;
        ReplayList.ItemsSource = null;
        ReplayScene.SetScene(null,"");
        if (returnToJournal)
        {
            AtlasPage.Visibility = Visibility.Visible;
            FocusJournal(previousJournalTask);
        }
        else
        {
            Home.Visibility = Visibility.Visible;
            ReplayButton.Focus();
        }
        sounds.Back();
    }

    void PlayReplayDouble(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton == MouseButton.Left && args.OriginalSource is DependencyObject target &&
            ItemsControl.ContainerFromElement(ReplayList,target) is ListBoxItem) PlayReplay(sender,args);
    }

    async void PlayReplay(object sender, RoutedEventArgs args)
    {
        if (playing || !ReplayPage.IsVisible || ReplayList.SelectedItem is not ReplayChoice choice) return;
        if (NeedsJak3Setup()) return;
        var edition = Selected;
        if (await RunGame(() => store.PrepareReplay(edition,choice.Id), null))
            FocusReplayRow(ReplayList.SelectedIndex);
    }

    void NavigateReplays(Key key)
    {
        switch (key)
        {
            case Key.Escape: CloseReplays(this,new()); break;
            case Key.F2: ToggleBosses(this,new()); break;
            case Key.PageUp or Key.BrowserBack or Key.Left: StepReplayPage(-1); break;
            case Key.PageDown or Key.BrowserForward or Key.Right: StepReplayPage(1); break;
            case Key.Up: MoveReplayRow(-1); break;
            case Key.Down: MoveReplayRow(1); break;
            case Key.Enter or Key.Space:
                if (Keyboard.FocusedElement is Button button) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else PlayReplay(this,new());
                break;
        }
    }
}
