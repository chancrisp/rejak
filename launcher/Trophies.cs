using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

public partial class MainWindow
{
    private const int PageSize = 10;
    private TrophyRow[] collectionRows = [];
    private int currentPage;
    private int PageCount => (collectionRows.Length + PageSize - 1) / PageSize;

    private sealed record TrophyRow(Trophy Item, BitmapSource? TierImage, Lazy<BitmapSource?> Illustration)
    {
        public BitmapSource? Cup => Item.Earned ? TierImage : null;
        public string State => $"{Item.Tier} / {(Item.Earned ? "Earned" : "Locked")}";
        public string Description => $"{Item.Title}, {State}, {Item.Requirement}";
    }

    private void OpenTrophies(object sender, RoutedEventArgs e)
    {
        if (playing || !Home.IsVisible) return;
        try
        {
            var profile = store.ProfilePath(Selected);
            var trophies = TrophyStore.Read(profile, section);
            var title = section.Id();
            var local = Path.Combine(profile, "OpenGOAL", title, "trophies");
            var bundled = Path.Combine(installation.Project, "game", "assets", title, "trophies");
            var shared = Path.Combine(installation.Project, "game", "assets", "jak1", "trophies");
            BitmapSource? Art(string file) => TrophyArtwork.Load(local, bundled, file);
            var cups = trophies.Select(t => t.Tier).Distinct()
                .ToDictionary(tier => tier, tier => TrophyArtwork.Load(local, shared, tier.ToLowerInvariant() + ".png"));

            CollectionTitle.Text = $"{EditionName} trophies";
            CollectionCount.Text = $"{trophies.Count(t => t.Earned)} / {trophies.Count} earned";
            collectionRows = trophies.Select(t =>
                new TrophyRow(t, cups[t.Tier], new(() => Art(t.Icon)))).ToArray();
            Home.Visibility = Visibility.Collapsed;
            Collection.Visibility = Visibility.Visible;
            FocusTrophy(0);
            sounds.Confirm();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report(error);
        }
    }

    private void ShowTrophy(object sender, SelectionChangedEventArgs e)
    {
        if (TrophyList.SelectedItem is not TrophyRow row)
        {
            // Ctrl-click can clear a single-selection ListBox. Keep the detail tied to its row.
            if (Collection.IsVisible && e.RemovedItems.Count == 1 && TrophyList.Items.Contains(e.RemovedItems[0]))
                TrophyList.SelectedItem = e.RemovedItems[0];
            return;
        }
        TrophyArt.Source = row.Illustration.Value ?? row.TierImage;
        TrophyArt.Visibility = TrophyArt.Source == null ? Visibility.Collapsed : Visibility.Visible;
        TrophyCup.Source = row.Illustration.Value != null ? row.TierImage : null;
        TrophyCup.Visibility = TrophyCup.Source == null ? Visibility.Collapsed : Visibility.Visible;
        TrophyState.Text = row.State;
        var goal = row.Item.Requirement;
        // Keep noun phrases like "Precursor Orbs" on the same line.
        int split = goal.Length <= 23 ? -1 : goal.LastIndexOf(' ', sequel ? goal.Length / 2 + 3 : 20);
        GoalFirst.Text = split < 0 ? goal : goal[..split];
        GoalSecond.Text = split < 0 ? "" : goal[(split + 1)..];
        if (e.RemovedItems.Count != 0 && Mouse.LeftButton == MouseButtonState.Pressed) sounds.Move();
    }

    private void FocusTrophy(int index)
    {
        int page = index / PageSize;
        if (TrophyList.ItemsSource == null || page != currentPage)
        {
            currentPage = page;
            TrophyList.ItemsSource = collectionRows.Skip(page * PageSize).Take(PageSize).ToArray();
            PageNumber.Text = $"{page + 1} / {PageCount}";
            AutomationProperties.SetName(TrophyList,
                $"{CollectionTitle.Text}, {CollectionCount.Text}, page {page + 1} of {PageCount}");
            TrophyList.UpdateLayout();
        }
        TrophyList.SelectedIndex = index % PageSize;
        if (TrophyList.ItemContainerGenerator.ContainerFromIndex(index % PageSize) is ListBoxItem item)
            item.Focus();
    }

    private void ChangePage(int step)
    {
        int page = (currentPage + step + PageCount) % PageCount;
        FocusTrophy(Math.Min(page * PageSize + TrophyList.SelectedIndex, collectionRows.Length - 1));
        sounds.Move();
    }

    private void PageClick(object sender, RoutedEventArgs e) => ChangePage(sender == PreviousTrophies ? -1 : 1);

    private void TrophyWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        ChangePage(e.Delta < 0 ? 1 : -1);
        e.Handled = true;
    }

    private void NavigateTrophies(Key key)
    {
        int last = collectionRows.Length - 1;
        switch (key)
        {
            case Key.Escape:
            case Key.F2:
            case Key.Enter or Key.Space when TrophyBack.IsFocused:
                CloseTrophies(this, new());
                break;
            case Key.Left or Key.PageUp: ChangePage(-1); break;
            case Key.Right or Key.PageDown: ChangePage(1); break;
            case Key.Up:
            case Key.Down:
                int step = key == Key.Up ? -1 : 1;
                int next = currentPage * PageSize + TrophyList.SelectedIndex + step;
                if (TrophyBack.IsFocused) FocusTrophy(step < 0 ? last : 0);
                else if (next < 0 || next > last) TrophyBack.Focus();
                else FocusTrophy(next);
                break;
        }
    }

    private void CloseTrophies(object sender, RoutedEventArgs e)
    {
        Collection.Visibility = Visibility.Collapsed;
        TrophyList.ItemsSource = null;
        collectionRows = [];
        TrophyArt.Source = TrophyCup.Source = null;
        Home.Visibility = Visibility.Visible;
        Trophies.Focus();
        sounds.Back();
    }
}
