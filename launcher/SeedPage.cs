using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ReJak.Launcher;

public partial class MainWindow
{
    SeedProgress harvest;
    SeedChapter seedChapter;
    bool rainRow;

    Button[] SeedNodes => [SeedStart, SeedSunTree, SeedRainTree, SeedSunEnd, SeedRainEnd];

    // Keep the gap between a key icon and its label the same for every word
    // and every game, instead of letting fixed button widths eat the space.
    private static double PromptLabelWidth(GameTitle game, string text, double height, double fallback)
    {
        double natural = MenuText.NaturalWidth(game, text, height);
        return natural > 0 ? Math.Ceiling(natural) + 16 : fallback;
    }

    void OpenSeed(object sender, RoutedEventArgs args)
    {
        if (playing || !Home.IsVisible) return;
        try { harvest = store.ReadSeedProgress(); }
        catch (Exception error) { Report(error); return; }
        Home.Visibility = Visibility.Collapsed;
        SeedPage.Visibility = Visibility.Visible;
        rainRow = harvest.Rain > 0 && harvest.Sun == 0;
        GoToChapter(harvest.Resume);
        sounds.Confirm();
    }

    void CloseSeed(object sender, RoutedEventArgs args)
    {
        if (playing) return;
        SeedPage.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        SeedButton.Focus();
        sounds.Back();
    }

    void FocusSeed(object sender, KeyboardFocusChangedEventArgs args) => SelectSeed(sender, args);

    void SelectSeed(object sender, RoutedEventArgs args)
    {
        if (playing || sender is not Button node) return;
        var index = Array.IndexOf(SeedNodes, node);
        if (index >= 0) ShowChapter((SeedChapter)index);
    }

    void DoubleClickSeed(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left || playing) return;
        args.Handled = true;
        SelectSeed(sender, args);
        PlaySeed(sender, args);
    }

    void GoToChapter(SeedChapter target)
    {
        ShowChapter(target);
        SeedNodes[(int)target].Focus();
    }

    void ShowChapter(SeedChapter target)
    {
        seedChapter = target;
        if (target != SeedChapter.Sandover)
            rainRow = target is SeedChapter.RainTree or SeedChapter.RainChamber;
        bool unlocked = harvest.Available(target);
        bool done = harvest.Finished(target);
        SeedBranches.Update(harvest, target);
        SeedBack.Width = PromptLabelWidth(section, "Back", SeedBack.Height, 111);
        string go = !unlocked ? "Show me" : done ? "Replay" : "Play";
        SeedGo.Content = go;
        SeedGo.Width = PromptLabelWidth(section, go, SeedGo.Height, 154);
        SeedHint.Text = target switch
        {
            SeedChapter.Sandover when harvest.Sun > 0 && harvest.Rain == 0 => "Plant in the rain to grow the other tree",
            SeedChapter.Sandover when harvest.Rain > 0 && harvest.Sun == 0 => "Plant in the sun to grow the other tree",
            SeedChapter.Sandover => "Gather three lights and choose where to plant the seed",
            SeedChapter.SunTree when !unlocked => "Plant in the sun in Sandover Village",
            SeedChapter.RainTree when !unlocked => "Plant in the rain in Sandover Village",
            SeedChapter.SunTree or SeedChapter.RainTree => "Climb the tree in Dead Town and take the key",
            SeedChapter.SunChamber when !unlocked => "Find the key in the Sun Tree",
            SeedChapter.RainChamber when !unlocked => "Find the key in the Rain Tree",
            SeedChapter.SunChamber => "Light the three sun seals beneath the temple",
            _ => "Light the three rain seals beneath the temple"
        };
        var nodes = SeedNodes;
        for (var i = 0; i < nodes.Length; ++i)
        {
            var chapter = (SeedChapter)i;
            var state = harvest.Finished(chapter) ? "complete" : harvest.Available(chapter) ? "available" : "locked";
            var game = i == 0 ? "Jak 1" : i <= 2 ? "Jak II" : "Jak 3";
            AutomationProperties.SetName(nodes[i], $"{game}, {nodes[i].Content}, {state}");
        }
        AutomationProperties.SetHelpText(SeedGo, SeedHint.Text);
    }

    void NavigateSeed(Key key)
    {
        var tree = rainRow ? SeedChapter.RainTree : SeedChapter.SunTree;
        var chamber = rainRow ? SeedChapter.RainChamber : SeedChapter.SunChamber;
        bool footer = SeedBack.IsFocused || SeedGo.IsFocused;
        switch (key)
        {
            case Key.Escape: CloseSeed(this, new()); return;
            case Key.Enter or Key.Space:
                if (SeedBack.IsFocused) CloseSeed(this, new());
                else PlaySeed(this, new());
                return;
            case Key.Left or Key.Right when footer:
                (SeedGo.IsFocused ? SeedBack : SeedGo).Focus();
                sounds.Move();
                return;
            case Key.Up or Key.Down when footer:
                GoToChapter(seedChapter);
                return;
            case Key.Left or Key.BrowserBack:
                GoToChapter(seedChapter == chamber ? tree : SeedChapter.Sandover);
                sounds.Move();
                break;
            case Key.Right or Key.BrowserForward:
                GoToChapter(seedChapter == SeedChapter.Sandover ? tree : chamber);
                sounds.Move();
                break;
            case Key.Up:
            case Key.Down:
                bool down = key == Key.Down;
                GoToChapter(seedChapter is SeedChapter.SunChamber or SeedChapter.RainChamber
                    ? down ? SeedChapter.RainChamber : SeedChapter.SunChamber
                    : down ? SeedChapter.RainTree : SeedChapter.SunTree);
                break;
        }
    }

    async void PlaySeed(object sender, RoutedEventArgs args)
    {
        if (playing || !SeedPage.IsVisible) return;
        var played = seedChapter;
        if (!harvest.Available(played))
        {
            var tree = rainRow ? SeedChapter.RainTree : SeedChapter.SunTree;
            GoToChapter(harvest.Available(tree) ? tree : SeedChapter.Sandover);
            sounds.Adjust();
            return;
        }
        var game = played switch
        {
            SeedChapter.Sandover => GameTitle.Jak1,
            SeedChapter.SunTree or SeedChapter.RainTree => GameTitle.Jak2,
            _ => GameTitle.Jak3
        };
        var edition = Selected;
        if (!await RunGame(() => store.PrepareSeed(played, edition), null, game)) return;
        try
        {
            var before = harvest;
            harvest = store.ReadSeedProgress();
            GoToChapter(played switch
            {
                SeedChapter.Sandover when harvest.Sun > before.Sun => SeedChapter.SunTree,
                SeedChapter.Sandover when harvest.Rain > before.Rain => SeedChapter.RainTree,
                SeedChapter.SunTree when harvest.Sun > before.Sun => SeedChapter.SunChamber,
                SeedChapter.RainTree when harvest.Rain > before.Rain => SeedChapter.RainChamber,
                _ => played
            });
        }
        catch (Exception error) { Report(error); }
    }
}
