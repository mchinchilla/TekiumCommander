using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Favorites;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// The places kept at hand (docs/adr/0056): the bar over the panels, when it is on, and the Ctrl/⌘+D menu either way.
/// Every change goes through <see cref="FavoriteList"/> and is saved at once; the items are rebuilt from what was saved.
/// </summary>
internal sealed partial class FavoritesViewModel : ObservableObject
{
    private readonly SettingsViewModel _settings;

    public FavoritesViewModel(SettingsViewModel settings)
    {
        _settings = settings;
        settings.PropertyChanged += OnSettingsChanged;
        Rebuild();
    }

    /// <summary>In the user's order.</summary>
    public ObservableCollection<FavoriteItem> Items { get; } = [];

    /// <summary>Whether the bar shows: a choice in Settings, off by default.</summary>
    public bool BarVisible
    {
        get => _settings.FavoritesBar;
        set => _settings.FavoritesBar = value;
    }

    [ObservableProperty]
    public partial bool HasAny { get; private set; }

    /// <summary>Whether <paramref name="location"/> is kept already.</summary>
    public bool Contains(VfsPath location) => FavoriteList.IndexOf(_settings.Favorites, location) >= 0;

    /// <summary>Keeps <paramref name="location"/> at the end, named after its folder; nothing when it is kept already.</summary>
    public void Add(VfsPath location) => _settings.ChooseFavorites(FavoriteList.Add(_settings.Favorites, location));

    /// <summary>Keeps <paramref name="location"/> at <paramref name="index"/>: a folder dropped on the bar (docs/adr/0058).</summary>
    public void Insert(VfsPath location, int index) => _settings.ChooseFavorites(FavoriteList.Insert(_settings.Favorites, location, index));

    public void Remove(FavoriteItem item) => _settings.ChooseFavorites(FavoriteList.Remove(_settings.Favorites, IndexOf(item)));

    public void Rename(FavoriteItem item, string? name) => _settings.ChooseFavorites(FavoriteList.Rename(_settings.Favorites, IndexOf(item), name));

    /// <summary>Points <paramref name="item"/> at <paramref name="location"/>, keeping its name.</summary>
    public void Relocate(FavoriteItem item, VfsPath location) =>
        _settings.ChooseFavorites(FavoriteList.Relocate(_settings.Favorites, IndexOf(item), location));

    /// <summary>Takes <paramref name="item"/> to <paramref name="to"/>, clamped to the list (dragging it along the bar).</summary>
    public void Move(FavoriteItem item, int to) => _settings.ChooseFavorites(FavoriteList.Move(_settings.Favorites, IndexOf(item), to));

    /// <summary>Where the item still is: what was saved, by place and name, so a stale item changes nothing.</summary>
    private int IndexOf(FavoriteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        IReadOnlyList<SavedFavorite> favorites = _settings.Favorites;
        return (uint)item.Index < (uint)favorites.Count && favorites[item.Index] == new SavedFavorite(item.Name, item.Location) ? item.Index : -1;
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Favorites))
        {
            Rebuild();
        }
        else if (e.PropertyName == nameof(SettingsViewModel.FavoritesBar))
        {
            OnPropertyChanged(nameof(BarVisible));
        }
    }

    private void Rebuild()
    {
        IReadOnlyList<SavedFavorite> favorites = _settings.Favorites;
        Items.Clear();
        for (int i = 0; i < favorites.Count; i++)
        {
            Items.Add(new FavoriteItem(i, favorites[i].Name, favorites[i].Location));
        }

        HasAny = Items.Count > 0;
    }
}
