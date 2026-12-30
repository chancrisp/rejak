using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

public partial class MainWindow
{
    private GameTitle section;
    private bool sequel => section != GameTitle.Jak1;
    private (GameTitle Title, Button Tab)[] tabs = [];
    private Button SelectedTab => tabs.First(entry => entry.Title == section).Tab;
    private RadioButton SelectedJak2Choice => Selected == Edition.Jak2Reimagined ? Jak2Reimagined : Jak2Original;

    private void InitializeSections(GameTitle start)
    {
        (GameTitle Title, Button Tab)[] choices =
            [(GameTitle.Jak1, Jak1Tab), (GameTitle.Jak2, Jak2Tab), (GameTitle.Jak3, Jak3Tab)];
        tabs = choices.Where(t => t.Title == GameTitle.Jak1 || installation.HasSource(t.Title)).ToArray();
        if (tabs.Length == 1) return;
        foreach (var choice in choices)
            ((StackPanel)choice.Tab.Parent).Visibility = tabs.Contains(choice) ? Visibility.Visible : Visibility.Collapsed;

        Home.IsVisibleChanged += (_, _) => UpdateGamePicker();
        Setup.IsVisibleChanged += (_, _) => UpdateGamePicker();
        Jak2Title.Source = ReadLocalScene(GameTitle.Jak2, "Title.png");
        Haven.Source = ReadLocalScene(GameTitle.Jak2, "Haven.png");
        Jak2Fallback.Visibility = Jak2Title.Source is null ? Visibility.Visible : Visibility.Collapsed;
        if (ReadLocalScene(GameTitle.Jak2, "Fortress.png") is { } prison)
            Resources["FortressScene"] = prison;
        Jak2Landscape.Source = ReadLocalScene(GameTitle.Jak2, "Reimagined.png") ?? Haven.Source
            ?? Resources["FortressScene"] as ImageSource;
        Jak3Title.Source = ReadLocalScene(GameTitle.Jak3, "Title.png");
        Jak3Logo.Visibility = Jak3Title.Source is null ? Visibility.Visible : Visibility.Collapsed;
        ShowSection(tabs.Any(t => t.Title == start) ? start : GameTitle.Jak1);
    }

    // Disc-derived scenes stay in the local build. A source checkout also works without them.
    private BitmapImage? ReadLocalScene(GameTitle title, string name)
    {
        var path = Path.Combine(installation.Work(title), "art", name);
        if (!File.Exists(path)) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FileFormatException or NotSupportedException)
        {
            Debug.WriteLine(error);
            return null;
        }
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
        Jak1Mark.Visibility = sequel ? Visibility.Collapsed : Visibility.Visible;
        Jak2Mark.Visibility = Jak2Scene.Visibility = Jak2Editions.Visibility =
            title == GameTitle.Jak2 ? Visibility.Visible : Visibility.Collapsed;
        Jak3Mark.Visibility = Jak3Scene.Visibility = title == GameTitle.Jak3 ? Visibility.Visible : Visibility.Collapsed;
        FirstLogo.Visibility = Embers.Visibility = Faithful.Visibility = Reimagined.Visibility = Jak1Mark.Visibility;
        Title = sequel ? $"ReJak - {title.Label()}" : "ReJak";
        foreach (var t in tabs)
            AutomationProperties.SetItemStatus(t.Tab, t.Title == title ? "Selected" : "");
        MutedScenery.Source = null;
        foreach (string key in new[] { "MenuScene", "MenuTint", "ControlsTint", "OptionsTint" })
            Stage.Resources.Remove(key);
        if (title == GameTitle.Jak3)
        {
            if (!Resources.Contains("SpargusScene"))
                Resources["SpargusScene"] = (ImageSource?)ReadLocalScene(GameTitle.Jak3, "Spargus.png") ?? Wasteland.Draw();
            Stage.Resources["MenuScene"] = Resources["SpargusScene"];
            Stage.Resources["MenuTint"] = new SolidColorBrush(Color.FromArgb(169, 31, 12, 5));
            Stage.Resources["ControlsTint"] = new SolidColorBrush(Color.FromArgb(190, 31, 12, 5));
            Stage.Resources["OptionsTint"] = new SolidColorBrush(Color.FromArgb(151, 31, 12, 5));
        }
        else if (title == GameTitle.Jak2)
        {
            if (Resources["FortressScene"] is ImageSource scene) Stage.Resources["MenuScene"] = scene;
            Stage.Resources["MenuTint"] = new SolidColorBrush(Color.FromArgb(184, 14, 16, 18));
            Stage.Resources["ControlsTint"] = new SolidColorBrush(Color.FromArgb(198, 14, 16, 18));
            Stage.Resources["OptionsTint"] = new SolidColorBrush(Color.FromArgb(159, 14, 16, 18));
        }
        ChooseEdition(this, new());
        UpdateGamePicker();
    }
}
