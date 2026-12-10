using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Views;

/// <summary>The favorites bar and the Ctrl/⌘+D menu (docs/adr/0056).</summary>
internal sealed partial class MainWindow
{
    /// <summary>How far a chip goes before a press becomes a drag, in device-independent pixels.</summary>
    private const double DragThreshold = 4;

    private FavoriteItem? _pressedFavorite;
    private Point _pressedAt;
    private Button? _draggedChip;

    /// <summary>A drag just ended on a chip: the click its release raises is not an open.</summary>
    private bool _dropped;

    private void WireFavorites(MainWindowViewModel viewModel)
    {
        FavoritesStrip.AddHandler(Button.ClickEvent, OnFavoriteClick);
        FavoritesStrip.AddHandler(PointerPressedEvent, OnFavoritePressed, RoutingStrategies.Tunnel);
        FavoritesStrip.AddHandler(PointerMovedEvent, OnFavoriteMoved, RoutingStrategies.Tunnel);
        FavoritesStrip.AddHandler(PointerReleasedEvent, OnFavoriteReleased, RoutingStrategies.Tunnel);
        FavoritesBar.AddHandler(ContextRequestedEvent, OnFavoritesContext);
        FavoritesBar.LayoutUpdated += (_, _) =>
            FavoritesMoreButton.IsVisible = FavoritesStrip.ItemsPanelRoot is FavoritesPanel { Overflowing: true };
        FavoritesMoreButton.Click += (_, _) => ShowFavoritesMenu(FavoritesMoreButton, PlacementMode.BottomEdgeAlignedRight);
        FavoritesToggleItem.Click += (_, _) => viewModel.Favorites.BarVisible = !viewModel.Favorites.BarVisible;
        RelabelFavorites();
        viewModel.Strings.LanguageChanged += (_, _) => RelabelFavorites();
        viewModel.Favorites.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FavoritesViewModel.BarVisible))
            {
                RelabelFavorites();
            }
        };
    }

    private void RelabelFavorites()
    {
        if (_viewModel is not null)
        {
            FavoritesToggleItem.Header = _viewModel.Favorites.BarVisible ? _viewModel.Strings.FavoritesBarHide : _viewModel.Strings.FavoritesBarShow;
        }
    }

    /// <summary>
    /// Ctrl+D (⌘D): every favorite, and keeping the active panel's folder, over the active panel; with or without the bar.
    /// </summary>
    private void ShowFavoritesMenu() => ShowFavoritesMenu(ActiveView, PlacementMode.Center);

    private void ShowFavoritesMenu(Control anchor, PlacementMode placement)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        FavoritesViewModel favorites = viewModel.Favorites;
        var items = new List<Control>(favorites.Items.Count + 4);
        var add = new MenuItem { Header = viewModel.Strings.FavoritesAdd, IsEnabled = viewModel.Active.HasPlace && !favorites.Contains(viewModel.Active.Place) };
        add.Click += (_, _) => favorites.Add(viewModel.Active.Place);
        items.Add(add);
        if (favorites.HasAny)
        {
            items.Add(new Separator());
        }

        foreach (FavoriteItem favorite in favorites.Items)
        {
            var open = new MenuItem { Header = favorite.Name, Icon = GlyphOf(favorite) };
            ToolTip.SetTip(open, favorite.Address);
            open.Click += async (_, _) => await OpenFavoriteAsync(favorite, newTab: false);
            items.Add(open);
        }

        items.Add(new Separator());
        var bar = new MenuItem { Header = favorites.BarVisible ? viewModel.Strings.FavoritesBarHide : viewModel.Strings.FavoritesBarShow };
        bar.Click += (_, _) => favorites.BarVisible = !favorites.BarVisible;
        items.Add(bar);
        Open(new ContextMenu { ItemsSource = items, Placement = placement }, anchor);
    }

    /// <summary>Right-click on a chip: what can be done to it; on the bar's empty part, adding one and hiding the bar.</summary>
    private void OnFavoritesContext(object? sender, ContextRequestedEventArgs e)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        e.Handled = true;
        FavoritesViewModel favorites = viewModel.Favorites;
        if (e.Source is not Control { DataContext: FavoriteItem favorite } chip)
        {
            ShowFavoritesMenu(FavoritesBar, PlacementMode.Pointer);
            return;
        }

        var rename = new MenuItem { Header = viewModel.Strings.FavoritesRename };
        rename.Click += async (_, _) =>
        {
            if (_prompts is not null && await _prompts.AskFavoriteNameAsync(favorite.Name) is { } name)
            {
                favorites.Rename(favorite, name);
            }
        };
        var relocate = new MenuItem { Header = viewModel.Strings.FavoritesRelocate, IsEnabled = viewModel.Active.HasPlace && favorite.Location != viewModel.Active.Place && !favorites.Contains(viewModel.Active.Place) };
        relocate.Click += (_, _) => favorites.Relocate(favorite, viewModel.Active.Place);
        var earlier = new MenuItem { Header = viewModel.Strings.FavoritesMoveEarlier, IsEnabled = favorite.Index > 0 };
        earlier.Click += (_, _) => favorites.Move(favorite, favorite.Index - 1);
        var later = new MenuItem { Header = viewModel.Strings.FavoritesMoveLater, IsEnabled = favorite.Index < favorites.Items.Count - 1 };
        later.Click += (_, _) => favorites.Move(favorite, favorite.Index + 1);
        var remove = new MenuItem { Header = viewModel.Strings.FavoritesRemove };
        remove.Click += (_, _) => favorites.Remove(favorite);
        Control[] items = [rename, relocate, new Separator(), earlier, later, new Separator(), remove];
        Open(new ContextMenu { ItemsSource = items, Placement = PlacementMode.Bottom }, chip);
    }

    /// <summary>The favorites menu or a chip's menu last opened: what tests pick from.</summary>
    internal ContextMenu? FavoritesMenu { get; private set; }

    /// <summary>Opens <paramref name="menu"/> at <paramref name="anchor"/>; the rows have the keyboard again once it closes.</summary>
    private void Open(ContextMenu menu, Control anchor)
    {
        menu.Closed += (_, _) => ActiveView.FocusRows();
        FavoritesMenu = menu;
        menu.Open(anchor);
    }

    private PathIcon GlyphOf(FavoriteItem favorite) => new()
    {
        Width = 12,
        Height = 12,
        Data = this.TryFindResource(favorite.IsRemote ? "TcConnectionsGlyph" : "TcFolderGlyph", out object? glyph) ? glyph as Geometry : null,
    };

    private async Task OpenFavoriteAsync(FavoriteItem favorite, bool newTab)
    {
        if (_viewModel is null)
        {
            return;
        }

        await _viewModel.OpenFavoriteAsync(favorite, newTab);
        ActiveView.FocusRows();
    }

    private async void OnFavoriteClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Control { DataContext: FavoriteItem favorite })
        {
            return;
        }

        e.Handled = true;
        if (_dropped)
        {
            _dropped = false;
            return;
        }

        await OpenFavoriteAsync(favorite, newTab: false);
    }

    private void OnFavoritePressed(object? sender, PointerPressedEventArgs e)
    {
        _dropped = false;
        _pressedFavorite = e.GetCurrentPoint(FavoritesStrip).Properties.IsLeftButtonPressed && e.Source is Control { DataContext: FavoriteItem favorite }
            ? favorite
            : null;
        _pressedAt = e.GetPosition(FavoritesStrip);
    }

    private void OnFavoriteMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedFavorite is null || _draggedChip is not null)
        {
            return;
        }

        Point at = e.GetPosition(FavoritesStrip);
        if (Math.Abs(at.X - _pressedAt.X) < DragThreshold && Math.Abs(at.Y - _pressedAt.Y) < DragThreshold)
        {
            return;
        }

        _draggedChip = (e.Source as Control)?.FindAncestorOfType<Button>(includeSelf: true);
        _draggedChip?.Classes.Add("dragging");
    }

    /// <summary>A middle click opens the favorite in a new tab; a drag's release puts the chip where it was dropped.</summary>
    private async void OnFavoriteReleased(object? sender, PointerReleasedEventArgs e)
    {
        FavoriteItem? pressed = _pressedFavorite;
        Button? dragged = _draggedChip;
        _pressedFavorite = null;
        _draggedChip = null;
        if (e.InitialPressMouseButton == MouseButton.Middle && e.Source is Control { DataContext: FavoriteItem favorite })
        {
            e.Handled = true;
            await OpenFavoriteAsync(favorite, newTab: true);
            return;
        }

        if (dragged is null || pressed is null || _viewModel is null)
        {
            return;
        }

        dragged.Classes.Remove("dragging");
        _dropped = true;   // the button may still raise its click on this release
        _viewModel.Favorites.Move(pressed, DropIndex(e.GetPosition(FavoritesStrip)));
    }

    /// <summary>
    /// Where a chip dropped at <paramref name="at"/> goes: before the first shown chip whose middle is past it, in reading
    /// order (the strip's own coordinates are logical, so a right-to-left window needs nothing more).
    /// </summary>
    private int DropIndex(Point at)
    {
        if (FavoritesStrip.ItemsPanelRoot is not { } panel)
        {
            return 0;
        }

        int shown = 0;
        foreach (Control child in panel.Children)
        {
            if (child.Bounds.Width <= 0)
            {
                break;   // past the last chip that fits
            }

            Point? middle = child.TranslatePoint(new Point(child.Bounds.Width / 2, 0), FavoritesStrip);
            if (middle is { } m && at.X < m.X)
            {
                return shown;
            }

            shown++;
        }

        return shown;
    }
}
