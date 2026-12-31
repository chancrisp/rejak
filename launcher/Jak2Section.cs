using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReJak.Launcher;

public partial class MainWindow
{
    private GameTitle section;
    private bool sequel => section != GameTitle.Jak1;
    private (GameTitle Title, Button Tab)[] tabs = [];
    private Button SelectedTab => tabs.First(entry => entry.Title == section).Tab;
    private (RadioButton Original, RadioButton Reimagined)? Choices => section switch
    {
        GameTitle.Jak1 => (Faithful, Reimagined),
        GameTitle.Jak2 => (Jak2Original, Jak2Reimagined),
        _ => null,
    };
    private RadioButton SelectedChoice =>
        Choices is { } pair && pair.Reimagined.IsChecked == true ? pair.Reimagined : Choices!.Value.Original;

    private void InitializeSections(GameTitle start)
    {
        (GameTitle Title, Button Tab)[] choices =
            [(GameTitle.Jak1, Jak1Tab), (GameTitle.Jak2, Jak2Tab), (GameTitle.Jak3, Jak3Tab)];
        tabs = choices.Where(t => t.Title == GameTitle.Jak1 || installation.HasSource(t.Title)).ToArray();
        if (tabs.Length == 1)
        {
            ShowSection(GameTitle.Jak1);
            return;
        }
        foreach (var choice in choices)
            ((StackPanel)choice.Tab.Parent).Visibility = tabs.Contains(choice) ? Visibility.Visible : Visibility.Collapsed;

        Home.IsVisibleChanged += (_, _) => UpdateGamePicker();
        Setup.IsVisibleChanged += (_, _) => UpdateGamePicker();
        ShowSection(tabs.Any(t => t.Title == start) ? start : GameTitle.Jak1);
    }

    private void UpdateGamePicker()
    {
        GamePicker.Visibility = tabs.Length > 1 && importing is null &&
                                (Home.Visibility == Visibility.Visible || Setup.Visibility == Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenJak1(object sender, RoutedEventArgs args) => SwitchGame(GameTitle.Jak1);
    private void OpenJak2(object sender, RoutedEventArgs args) => SwitchGame(GameTitle.Jak2);
    private void OpenJak3(object sender, RoutedEventArgs args) => SwitchGame(GameTitle.Jak3);

    private int AdjacentTab(Button tab, bool forward)
    {
        int index = Array.FindIndex(tabs, t => t.Tab == tab);
        return Math.Clamp(index + (forward ? 1 : -1), 0, tabs.Length - 1);
    }

    private void StepTab(bool forward)
    {
        var tab = tabs.First(t => t.Tab.IsFocused).Tab;
        tabs[AdjacentTab(tab, forward)].Tab.Focus();
    }

    private void StepGame(bool forward) => SwitchGame(tabs[AdjacentTab(SelectedTab, forward)].Title);

    private IntPtr SelectJak2Shortcut(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0 || wParam != IntPtr.Zero || lParam != IntPtr.Zero ||
            (message != Program.ShowOriginal && message != Program.ShowReimagined)) return IntPtr.Zero;
        handled = true;
        if (!IsLoaded || !IsEnabled || closing || playing || importing is not null ||
            !Home.IsVisible || !GamePicker.IsVisible || MenuNotice.IsVisible || Setup.IsVisible) return IntPtr.Zero;
        // A shortcut must never start a disc import or take over setup for another game.
        if (section != GameTitle.Jak2 && new GameSetup(installation, GameTitle.Jak2).Need() != SetupNeed.Nothing)
            return IntPtr.Zero;
        SwitchGame(GameTitle.Jak2);
        if (section != GameTitle.Jak2 || !Home.IsVisible) return IntPtr.Zero;
        (message == Program.ShowReimagined ? Jak2Reimagined : Jak2Original).IsChecked = true;
        return (IntPtr)1;
    }

    private void SwitchGame(GameTitle title)
    {
        if (!tabs.Any(t => t.Title == title) || playing || importing is not null || !GamePicker.IsVisible) return;
        if (section == title)
        {
            if (Home.IsVisible) Play.Focus();
            else if (Setup.IsVisible) (SetupRetry.IsVisible ? SetupRetry : SetupBrowse).Focus();
            return;
        }
        Setup.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        ShowSection(title);
        StartSetup();
    }

    private void ShowSection(GameTitle title)
    {
        section = title;
        Stage.SetValue(MenuArt.TitleProperty, title);
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        Jak1Mark.Visibility = Jak1Editions.Visibility = When(title == GameTitle.Jak1);
        Jak2Mark.Visibility = Jak2Editions.Visibility = When(title == GameTitle.Jak2);
        Jak3Mark.Visibility = When(title == GameTitle.Jak3);
        GameScene.Source = (ImageSource)Resources[$"{title}Title"];
        SceneFade.Offset = title == GameTitle.Jak1 ? .66 : .55; // Its logo reaches further down.
        Title = sequel ? $"ReJak - {title.Label()}" : "ReJak";
        foreach (var t in tabs)
            AutomationProperties.SetItemStatus(t.Tab, t.Title == title ? "Selected" : "");
        MutedScenery.Source = null;
        foreach (string key in new[] { "MenuScene", "MenuTint", "ControlsTint", "OptionsTint" })
            Stage.Resources.Remove(key);
        if (sequel) Stage.Resources["MenuScene"] = Resources[$"{title}Menu"];
        if (title == GameTitle.Jak3)
        {
            Stage.Resources["MenuTint"] = new SolidColorBrush(Color.FromArgb(169, 31, 12, 5));
            Stage.Resources["ControlsTint"] = new SolidColorBrush(Color.FromArgb(190, 31, 12, 5));
            Stage.Resources["OptionsTint"] = new SolidColorBrush(Color.FromArgb(151, 31, 12, 5));
        }
        else if (title == GameTitle.Jak2)
        {
            Stage.Resources["MenuTint"] = new SolidColorBrush(Color.FromArgb(184, 14, 16, 18));
            Stage.Resources["ControlsTint"] = new SolidColorBrush(Color.FromArgb(198, 14, 16, 18));
            Stage.Resources["OptionsTint"] = new SolidColorBrush(Color.FromArgb(159, 14, 16, 18));
        }
        ChooseEdition(this, new());
        UpdateGamePicker();
    }
}
