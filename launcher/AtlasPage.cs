using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ReJak.Launcher;

public partial class MainWindow
{
    AtlasArea[] regions = [];
    CampaignSlot[] slots = [];
    CampaignSlot? activeSlot;
    GameJournal? journal;
    AtlasProgress? atlas;
    SaveImport? pendingSave;
    bool missingOnly, showClue;
    int kindIndex, journalPage, previousJournalTask;
    sealed record JournalLine(int Task, string Name, bool Complete);
    const int JournalRows = 8;
    sealed record RegionLine(string Name, string Count, bool Complete)
    {
        public string Spoken => $"{Name}, {Count} orbs";
    }
    enum PinFilter { All, Orbs, Hidden, Flies, Cells }
    PinFilter[] pinFilters = [];
    PinFilter Filter => pinFilters[kindIndex];
    string AtlasFolder => Path.Combine(installation.Art, "Atlas", section.Id());
    AtlasArea? Region => AtlasAreas.SelectedIndex >= 0 && AtlasAreas.SelectedIndex < regions.Length
        ? regions[AtlasAreas.SelectedIndex] : null;
    static bool AtlasError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException
        or JsonException or NotSupportedException or FileFormatException;

    void OpenAtlas(object sender, RoutedEventArgs args)
    {
        if (playing || !Home.IsVisible) return;
        if (installation.IsDownload && NeedsJak3Setup()) return;
        try
        {
            regions = AtlasIndex.Read(AtlasFolder, section, Selected == Edition.Reimagined);
            journal = GameJournal.Read(AtlasFolder);
            WorldMap.SelectionChanged = ShowMapDetail;
            kindIndex = 0;
            pinFilters = section switch
            {
                GameTitle.Jak1 => [PinFilter.All,PinFilter.Orbs,PinFilter.Hidden,PinFilter.Flies,PinFilter.Cells],
                GameTitle.Jak2 => [PinFilter.Orbs],
                _ => [PinFilter.Orbs,PinFilter.Hidden]
            };
            AtlasJournal.Visibility = Visibility.Collapsed;
            MapPane.Visibility = Visibility.Visible;
            WorldMap.IsEnabled = AtlasPlus.IsEnabled = AtlasMinus.IsEnabled =
                AtlasFit.IsEnabled = AtlasHint.IsEnabled = true;
            AtlasTasks.Content = section == GameTitle.Jak1 ? "Objectives" : "Missions";
            AtlasPage.Visibility = Visibility.Visible;
            Home.Visibility = Visibility.Collapsed;
            LoadSlots();
            sounds.Confirm();
        }
        catch (Exception error) when (AtlasError(error))
        {
            AtlasPage.Visibility = Visibility.Collapsed;
            Home.Visibility = Visibility.Visible;
            Report(error is DirectoryNotFoundException or FileNotFoundException
                ? new IOException($"The local {section.Label()} maps are missing. Rebuild the atlas from the extracted game.") : error);
        }
    }

    void CloseAtlas(object sender, RoutedEventArgs args)
    {
        if (pendingSave is not null || SourceSheet.IsVisible) { DismissImport(sender,args); return; }
        AtlasPage.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        AtlasButton.Focus();
        sounds.Back();
    }

    void LoadSlots(int preferred = 0)
    {
        var folder = CampaignSlot.Folder(store.ProfilePath(Selected), section);
        slots = CampaignSlot.Read(folder, section).Where(s => s.Occupied).ToArray();
        activeSlot = slots.FirstOrDefault(s => s.Number == preferred) ?? slots.FirstOrDefault(s => s.Save is not null)
                     ?? slots.FirstOrDefault();
        ShowSlot();
    }

    void CycleSlot(object sender, RoutedEventArgs args)
    {
        if (slots.Length < 2 || activeSlot is null) return;
        activeSlot = slots[(Array.IndexOf(slots,activeSlot) + 1) % slots.Length];
        ShowSlot();
        sounds.Adjust();
    }

    void ShowSlot()
    {
        var bank = activeSlot?.Save;
        atlas = new(section,regions,bank);
        var owner = section == GameTitle.Jak1 ? $"Jak 1  /  {EditionName}" : EditionName;
        AtlasEdition.Text = owner;
        missingOnly = bank is not null && atlas.Consistent;
        AtlasSlot.Content = activeSlot is null ? "No campaign save" : bank is null ?
            $"{activeSlot.Name}   /   Unreadable" :
            $"{activeSlot.Name}   /   {journal!.Location(bank, regions)}";
        if (slots.Length > 1) AtlasSlot.Content += "   ▸";
        AtlasSlot.IsEnabled = slots.Length > 1;
        AutomationProperties.SetName(AtlasSlot, "Switch save, " + AtlasSlot.Content);
        AtlasMissing.IsEnabled = bank is not null && atlas.Consistent;
        AtlasFilter.IsEnabled = pinFilters.Length > 1;
        bool first = section == GameTitle.Jak1;
        bool tracked = bank is not null && atlas.Consistent;
        string Counter(int? value, int total) => value is null ? $"{total}" : $"{value}/{total}";
        AtlasOrbs.Text = Counter(bank?.Orbs,atlas.WorldTotal + atlas.RewardTotal);
        AtlasCells.Text = first ? Counter(bank?.Cells,101) :
            Counter(tracked ? atlas.WorldOrbs : null,atlas.WorldTotal);
        AtlasFlies.Text = first ? Counter(bank?.Flies,112) :
            Counter(tracked ? atlas.RewardOrbs : null,atlas.RewardTotal);
        AtlasOrbLabel.Text = "Orbs";
        AtlasCellLabel.Text = first ? "Power cells" : "On map";
        AtlasFlyLabel.Text = first ? "Scout flies" : "Challenges";
        AtlasPercent.Text = bank is null ? "-" : $"{bank.Percent:0.#}%";
        AtlasTotals.Text = bank is null ? "All locations" : !tracked ?
            "Totals differ. Showing all locations." : "";
        AutomationProperties.SetName(AtlasPercent,bank is null ? "No progress" :
            $"{AtlasPercent.Text} complete, {AtlasOrbs.Text} orbs, {AtlasCells.Text} {AtlasCellLabel.Text}, " +
            $"{AtlasFlies.Text} {AtlasFlyLabel.Text}");
        if (activeSlot?.Damaged == true && bank is not null)
            AtlasTotals.Text = "One copy is damaged. Showing the readable save.";
        int focus = 0;
        string? room = bank is null ? null : journal!.Routes.GetValueOrDefault(bank.Checkpoint);
        AtlasAreas.Items.Clear();
        for (int i = 0; i < regions.Length; i++)
        {
            var a = regions[i];
            if (room is not null && a.Markers.Any(m => m.Room == room)) focus = i;
            AtlasAreas.Items.Add(new RegionLine(a.Title,Counter(tracked ? atlas.Orbs(a) : null,a.OrbCount),
                tracked && atlas.Orbs(a)==a.OrbCount));
        }
        FocusRow(AtlasAreas,focus);
    }

    void StepAtlasArea(object sender, RoutedEventArgs args) => MoveRegion(sender == AtlasPrev ? -1 : 1);
    void ScrollAtlasArea(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        MoveRegion(e.Delta > 0 ? -1 : 1);
    }

    void MoveRegion(int delta)
    {
        int next = (AtlasAreas.SelectedIndex+regions.Length+delta)%regions.Length;
        FocusRow(AtlasAreas,next);
    }

    void SelectAtlasArea(object sender, SelectionChangedEventArgs e)
    {
        if (AtlasAreas.SelectedItem is null && e.RemovedItems.Count == 1 &&
            AtlasAreas.Items.Contains(e.RemovedItems[0]))
        {
            AtlasAreas.SelectedItem = e.RemovedItems[0];
            return;
        }
        if (Region is null || atlas is null) return;
        showClue = false;
        journalPage = 0;
        RefreshPins();
        if (AtlasJournal.Visibility == Visibility.Visible) ShowJournalPage();
    }

    void ToggleAtlasFound(object sender, RoutedEventArgs args)
    {
        if (!AtlasMissing.IsEnabled) return;
        missingOnly = !missingOnly;
        RefreshPins();
    }

    void ChangeAtlasFilter(object sender, RoutedEventArgs args)
    {
        kindIndex = (kindIndex+1)%pinFilters.Length;
        RefreshPins();
    }

    void AdjustMap(object sender, RoutedEventArgs args)
    {
        if (sender == AtlasFit) WorldMap.ResetView();
        else WorldMap.ZoomBy(sender == AtlasPlus ? 1.6 : 1/1.6);
    }

    static string GroupName(PinFilter filter) => filter switch
    {
        PinFilter.All => "All pickups", PinFilter.Orbs => "Orbs", PinFilter.Hidden => "Hidden orbs",
        PinFilter.Flies => "Scout Flies", _ => "Power Cells"
    };

    void RefreshPins()
    {
        if (Region is not { } a || atlas is null) return;
        bool Include(AtlasMarker m) => Filter switch
        {
            PinFilter.Orbs => m.IsOrb, PinFilter.Hidden => m.Hidden, PinFilter.Flies => m.Kind==AtlasKind.Fly,
            PinFilter.Cells => m.Kind==AtlasKind.Cell, _ => true
        };
        var markers = a.Markers.Where(m => Include(m) && (!missingOnly || atlas.Taken(m)<m.Total))
                        .OrderBy(m => m.Z).ThenBy(m => m.X).ToArray();
        AtlasFilter.Content = GroupName(Filter) + (pinFilters.Length > 1 ? "   ▸" : "");
        AtlasMissing.Content = missingOnly ? "Missing only   ▸" : AtlasMissing.IsEnabled ? "Show all   ▸" : "All locations";
        AtlasMissing.Visibility = AtlasMissing.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            WorldMap.Display(AtlasFolder,a,atlas,markers);
            ShowMapDetail();
        }
        catch (Exception e) when (AtlasError(e))
        {
            AtlasPage.Visibility = Visibility.Collapsed;
            Home.Visibility = Visibility.Visible;
            Report(new IOException($"The {a.Title} map could not be opened. Rebuild this map before trying again.", e));
        }
    }

    void ToggleHint(object sender, RoutedEventArgs args)
    {
        showClue = !showClue;
        ShowMapDetail();
    }

    void ShowMapDetail()
    {
        if (Region is not { } a || atlas is null) return;
        var selected = WorldMap.Selection;
        string Counts(int value, int total, string noun) =>
            atlas.Bank is null || !atlas.Consistent ? $"{total} {noun}" : $"{value}/{total} {noun}";
        if (selected is null)
        {
            string counts = Counts(atlas.Orbs(a), a.OrbCount, "orbs");
            if (section == GameTitle.Jak1)
                counts += "    " + Counts(atlas.Flies(a),7,"flies") + "    " + Counts(atlas.Cells(a),a.Objectives.Length,"cells");
            AtlasLocation.Text = $"{a.Title}     {counts}";
            AtlasDetail.Text = Filter == PinFilter.Cells ? "Placed cells only. See Objectives for every reward."
                : WorldMap.VisibleMarkers.Length == 0 ? (missingOnly && a.Markers.Any(m => Filter switch
                {
                    PinFilter.Hidden => m.Hidden, PinFilter.Flies => m.Kind==AtlasKind.Fly,
                    _ => m.IsOrb
                }) ? "All collected" : "No matching pickups")
                : usingPad ? "Right to inspect   X to filter"
                : "Scroll to zoom    Drag to pan";
        }
        else
        {
            var status = atlas.Bank is null || !atlas.Consistent ? "" :
                atlas.Taken(selected)==selected.Total ? "Collected" : selected.Total > 1 ?
                $"{selected.Total-atlas.Taken(selected)} remaining" : "Missing";
            var count = selected.Total > 1 ? $"  × {selected.Total}" : "";
            AtlasLocation.Text = $"{selected.Name}{count}    {status}";
            AtlasDetail.Text = $"{a.Title}    ·    Height {selected.Y:0.#} m    ·    {Array.IndexOf(WorldMap.VisibleMarkers,selected)+1} of {WorldMap.VisibleMarkers.Length}";
        }
        if (showClue) AtlasDetail.Text = AtlasHints.For(a, selected);
        AtlasHint.Content = showClue ? "Hide" : "Hint";
        AutomationProperties.SetName(WorldMap,AtlasLocation.Text + ". " + AtlasDetail.Text);
    }

    void ToggleJournal(object sender, RoutedEventArgs args)
    {
        bool show = AtlasJournal.Visibility != Visibility.Visible;
        AtlasJournal.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MapPane.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        AtlasTasks.Content = show ? "Map" : section == GameTitle.Jak1 ? "Objectives" : "Missions";
        WorldMap.IsEnabled = AtlasPlus.IsEnabled = AtlasMinus.IsEnabled =
            AtlasFit.IsEnabled = AtlasHint.IsEnabled = !show;
        AtlasFilter.IsEnabled = !show && pinFilters.Length > 1;
        AtlasMissing.IsEnabled = !show && atlas is { Bank: not null, Consistent: true };
        journalPage = 0;
        if (show)
        {
            ShowJournalPage();
            FocusJournal();
        }
        else FocusRow(AtlasAreas, AtlasAreas.SelectedIndex);
    }

    void ShowJournalPage()
    {
        if (Region is not { } a || atlas is null || journal is null) return;
        var tasks = section == GameTitle.Jak1 ?
            ReplayLibrary.Area(a).Entries.Select(m => new AtlasObjective(m.Task, m.Name)).ToArray() :
            journal.Missions.Select(m => new AtlasObjective(m.Task,m.Name)).ToArray();
        var pages = (tasks.Length+JournalRows-1)/JournalRows;
        journalPage = (journalPage + pages)%pages;
        JournalTitle.Text = section == GameTitle.Jak1 ? a.Title : section.Label()+" missions";
        JournalNumber.Text = pages > 1 ? $"{journalPage+1} / {pages}" : "";
        JournalNext.Visibility = JournalPrevious.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        JournalEntries.Children.Clear();
        foreach (var t in tasks.Skip(journalPage*JournalRows).Take(JournalRows))
        {
            bool found = atlas.Complete(a,t.Task);
            bool playable = section == GameTitle.Jak1 || journal.Missions.Any(m => m.Task == t.Task && m.Checkpoint.Length > 0);
            var row = new Button
            {
                Style = (Style)AtlasPage.FindResource("JournalMission"),
                DataContext = new JournalLine(t.Task,t.Name,found),
                IsEnabled = playable
            };
            AutomationProperties.SetName(row,(playable ? "Replay " : "") + t.Name +
                (atlas.Bank is null ? "" : found ? ", complete" : ", incomplete"));
            row.Click += ChooseJournalReplay;
            JournalEntries.Children.Add(row);
        }
    }

    void ChooseJournalReplay(object sender, RoutedEventArgs e)
    {
        if (playing || !AtlasJournal.IsVisible || sender is not Button { IsEnabled: true, DataContext: JournalLine line })
            return;
        previousJournalTask = line.Task;
        ShowReplays(line.Task,true);
    }

    Button[] JournalChoices => JournalEntries.Children.OfType<Button>().Where(b => b.IsEnabled).ToArray();

    void FocusJournal(int task = -1)
    {
        var choices = JournalChoices;
        var target = choices.FirstOrDefault(b => b.DataContext is JournalLine line && line.Task == task);
        (target ?? choices.FirstOrDefault() ?? AtlasTasks).Focus();
    }

    void StepJournal(int step)
    {
        var choices = JournalChoices;
        int index = Array.FindIndex(choices, b => b.IsFocused);
        if (index < 0) { FocusJournal(); return; }
        if (index+step >= 0 && index+step < choices.Length)
            choices[index+step].Focus();
        else
        {
            if (JournalNext.IsVisible) PageJournal(step < 0 ? JournalPrevious : JournalNext,new());
            else MoveRegion(step);
            choices = JournalChoices;
            if (choices.Length == 0) AtlasTasks.Focus();
            else (step < 0 ? choices[^1] : choices[0]).Focus();
        }
    }

    void PageJournal(object sender, RoutedEventArgs args)
    {
        journalPage += sender == JournalPrevious ? -1 : 1;
        ShowJournalPage();
        FocusJournal();
    }

    void PreviewImport(object sender, RoutedEventArgs args)
    {
        if (pendingSave is not null || journal is null || playing) return;
        var normal = CampaignSlot.Folder(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),section);
        var sources = CampaignSlot.Read(normal,section).Where(slot => slot.Save is not null).ToArray();
        ShowSources(sources);
    }

    void ShowSources(CampaignSlot[] sources)
    {
        ImportChoices.Children.Clear();
        foreach (var slot in sources)
        {
            if (slot.Save is not { } bank || slot.Source is null) continue;
            var name = journal!.Location(bank,regions);
            var text = $"{slot.Name}     {name}     {bank.Percent:0.#}%     {bank.Orbs:N0} orbs";
            var choose = new Button { Content = text, Height = 52, Padding=new Thickness(10,9,10,9) };
            choose.Click += (_,_) =>
            {
                try { PreviewSaveFile(slot.Source); }
                catch (Exception error) when (AtlasError(error)) { Report(error); }
            };
            ImportChoices.Children.Add(choose);
        }
        AtlasContent.IsEnabled = false;
        SourceSheet.Visibility = Visibility.Visible;
        if (ImportChoices.Children.Count > 0) ImportChoices.Children[0].Focus();
        else ImportBrowse.Focus();
    }

    void BrowseSave(object sender, RoutedEventArgs args)
    {
        var chooser = new OpenFileDialog
        {
            Title = $"Choose an OpenGOAL {section.Label()} save",
            Filter = "OpenGOAL saves (bank*.bin)|bank*.bin|Backup save (*.bin)|*.bin",
            DefaultExt = ".bin", CheckFileExists = true, Multiselect = false, RestoreDirectory = true
        };
        var normal = CampaignSlot.Folder(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),section);
        if (Directory.Exists(normal)) chooser.InitialDirectory = normal;
        if (chooser.ShowDialog(this) != true) return;
        try { PreviewSaveFile(chooser.FileName); }
        catch (Exception e) when (AtlasError(e)) { Report(e); }
    }

    void PreviewSaveFile(string file)
    {
        CheckIdle();
        var plan = new SaveImport(file, section, journal!, store.ProfilePath(Selected), Selected == Edition.Reimagined);
        var b = plan.Save;
        ImportSource.Text = plan.Source;
        ImportSummary.Text = $"{journal!.Location(b,regions)}     {b.Percent:0.#}%     {b.Orbs:N0} orbs";
        ImportTarget.Text = $"Copy into {EditionName}, slot {plan.Destination}? The original stays in place.";
        pendingSave = plan;
        AtlasContent.IsEnabled = false;
        SourceSheet.Visibility = Visibility.Collapsed;
        ImportSheet.Visibility = Visibility.Visible;
        CancelImport.Focus();
    }

    void DismissImport(object sender, RoutedEventArgs args)
    {
        pendingSave = null;
        SourceSheet.Visibility = Visibility.Collapsed;
        ImportSheet.Visibility = Visibility.Collapsed;
        AtlasContent.IsEnabled = true;
        ImportSave.Focus();
    }

    void ApplyImport(object sender, RoutedEventArgs args)
    {
        if (playing || pendingSave is not { } plan) return;
        try
        {
            CheckIdle();
            plan.Copy();
            DismissImport(sender,args);
            if (AtlasJournal.IsVisible) ToggleJournal(sender,args);
            LoadSlots(plan.Destination);
            AtlasDetail.Text = $"Copied into slot {plan.Destination}. Choose Load Game to play this save.";
            sounds.Confirm();
        }
        catch (Exception e) when (AtlasError(e))
        {
            DismissImport(sender,args);
            Report(e);
        }
    }

    void NavigateAtlas(Key key)
    {
        bool confirm = key is Key.Enter or Key.Space;
        if (SourceSheet.IsVisible)
        {
            var choices = ImportChoices.Children.Cast<Button>().Append(ImportBrowse).Append(ImportReturn).ToArray();
            int index = Array.FindIndex(choices, c => c.IsFocused);
            if (key == Key.Escape) DismissImport(this,new());
            else if (confirm && index >= 0) choices[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else if (key is Key.Left or Key.Right or Key.Up or Key.Down)
                choices[(index + (key is Key.Left or Key.Up ? -1 : 1) + choices.Length) % choices.Length].Focus();
            return;
        }
        if (pendingSave is not null)
        {
            if (key == Key.Escape) DismissImport(this,new());
            else if (key is Key.Left or Key.Up) ConfirmImport.Focus();
            else if (key is Key.Right or Key.Down) CancelImport.Focus();
            else if (confirm && ConfirmImport.IsFocused) ApplyImport(this,new());
            else if (confirm && CancelImport.IsFocused) DismissImport(this,new());
            return;
        }
        bool book = AtlasJournal.IsVisible;
        if (key == Key.Escape)
        {
            if (book) ToggleJournal(this,new());
            else if (WorldMap.IsFocused) FocusRow(AtlasAreas,AtlasAreas.SelectedIndex);
            else CloseAtlas(this,new());
            return;
        }
        if (key is Key.F4 or Key.BrowserBack) { PreviewImport(this,new()); return; }
        if (key == Key.F2) { ToggleJournal(this,new()); return; }
        if (book && key == Key.F6)
        {
            var choices = JournalChoices;
            if ((choices.FirstOrDefault(b => b.IsFocused) ?? choices.FirstOrDefault()) is { } chosen)
                ChooseJournalReplay(chosen,new());
            return;
        }
        if (key == Key.F1 && !book) { ChangeAtlasFilter(this,new()); return; }
        if (key == Key.F3 && !book) { ToggleAtlasFound(this,new()); return; }
        if (key is Key.PageUp or Key.PageDown or Key.BrowserForward)
        {
            if (book && JournalNext.IsVisible) PageJournal(key == Key.PageUp ? JournalPrevious : JournalNext,new());
            else if (book) { MoveRegion(key == Key.PageUp ? -1 : 1); FocusJournal(); }
            else MoveRegion(key == Key.PageUp ? -1 : 1);
            return;
        }
        if (confirm && Keyboard.FocusedElement is Button button)
        {
            if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }
        if (book && JournalEntries.IsKeyboardFocusWithin)
        {
            if (key == Key.Left) FocusRow(AtlasAreas,AtlasAreas.SelectedIndex);
            else if (key == Key.Up || key == Key.Down) StepJournal(key == Key.Up ? -1 : 1);
            else if (key == Key.Right && JournalNext.IsVisible) PageJournal(JournalNext,new());
            else if (key == Key.Right) { MoveRegion(1); FocusJournal(); }
            return;
        }
        if (WorldMap.IsFocused)
        {
            if (key == Key.Left) WorldMap.Step(-1);
            if (key == Key.Right) WorldMap.Step(1);
            if (key == Key.Up) WorldMap.ZoomBy(1.6);
            if (key == Key.Down) WorldMap.ZoomBy(1/1.6);
            if (confirm) ToggleHint(this,new());
            return;
        }
        if (AtlasAreas.IsKeyboardFocusWithin)
        {
            if (key == Key.Up && AtlasAreas.SelectedIndex > 0) MoveRegion(-1);
            else if (key == Key.Down && AtlasAreas.SelectedIndex < regions.Length-1) MoveRegion(1);
            else if (key == Key.Left || key == Key.Down) AtlasTasks.Focus();
            else if (key == Key.Up) (AtlasSlot.IsEnabled ? AtlasSlot : AtlasTasks).Focus();
            else if (confirm || key == Key.Right)
            {
                if (book) FocusJournal();
                else
                {
                    WorldMap.Focus();
                    if (WorldMap.Selection is null) WorldMap.Step(1);
                }
            }
            return;
        }
        Button[] footer = [AtlasTasks, ImportSave, AtlasBack];
        int idx = Array.FindIndex(footer,b => b.IsFocused);
        if (idx >= 0 && key is Key.Left or Key.Right)
        {
            footer[(idx+(key==Key.Left ? 2 : 1))%3].Focus();
            return;
        }
        if (idx >= 0 && key == Key.Down && AtlasSlot.IsEnabled) { AtlasSlot.Focus(); return; }
        if (book && key is Key.Left or Key.Right)
        {
            PageJournal(key == Key.Left ? JournalPrevious : JournalNext,new());
            return;
        }
        if (key is Key.Up or Key.Down or Key.Left or Key.Right)
            FocusRow(AtlasAreas,AtlasAreas.SelectedIndex);
    }
}
