using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.Core.Favorites;

/// <summary>
/// Changes to the favorites (docs/adr/0056). Each gives a new list and leaves the one it was given as it was; one that
/// changes nothing (a place already kept, an index out of range) gives back the same list.
/// </summary>
internal static class FavoriteList
{
    /// <summary><paramref name="location"/> at the end, named after its folder; the same list when it is kept already or the list is full.</summary>
    public static IReadOnlyList<SavedFavorite> Add(IReadOnlyList<SavedFavorite> favorites, VfsPath location)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        if (favorites.Count >= FavoritesCodec.MaxFavorites || IndexOf(favorites, location) >= 0)
        {
            return favorites;
        }

        return [.. favorites, new SavedFavorite(NameOf(location), location)];
    }

    /// <summary>
    /// <paramref name="location"/> at <paramref name="index"/>, clamped to the list, named after its folder: a folder
    /// dropped on the bar (docs/adr/0058). The same list when it is kept already or the list is full.
    /// </summary>
    public static IReadOnlyList<SavedFavorite> Insert(IReadOnlyList<SavedFavorite> favorites, VfsPath location, int index)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        if (favorites.Count >= FavoritesCodec.MaxFavorites || IndexOf(favorites, location) >= 0)
        {
            return favorites;
        }

        var inserted = new List<SavedFavorite>(favorites.Count + 1);
        inserted.AddRange(favorites);
        inserted.Insert(Math.Clamp(index, 0, favorites.Count), new SavedFavorite(NameOf(location), location));
        return [.. inserted];
    }

    /// <summary>Where <paramref name="location"/> is kept; -1 when it is not.</summary>
    public static int IndexOf(IReadOnlyList<SavedFavorite> favorites, VfsPath location)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        for (int i = 0; i < favorites.Count; i++)
        {
            if (favorites[i].Location == location)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// A favorite's first name, as a tab's title: its folder's name; a server's root, the server; an archive's root,
    /// the archive; any other root, as the path bar shows it.
    /// </summary>
    public static string NameOf(VfsPath location) =>
        VfsPaths.TryGetParent(location, out _, out string? name) && !string.IsNullOrEmpty(name) ? name
        : location.Authority is { } server && location.Container is null ? server.Host
        : VfsPaths.Display(location);

    /// <summary>The one at <paramref name="from"/> taken to <paramref name="to"/>, clamped to the list.</summary>
    public static IReadOnlyList<SavedFavorite> Move(IReadOnlyList<SavedFavorite> favorites, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        if ((uint)from >= (uint)favorites.Count)
        {
            return favorites;
        }

        to = Math.Clamp(to, 0, favorites.Count - 1);
        if (to == from)
        {
            return favorites;
        }

        var moved = new List<SavedFavorite>(favorites);
        SavedFavorite favorite = moved[from];
        moved.RemoveAt(from);
        moved.Insert(to, favorite);
        return [.. moved];
    }

    /// <summary>A new name, trimmed and cut as saved; blank keeps the old one.</summary>
    public static IReadOnlyList<SavedFavorite> Rename(IReadOnlyList<SavedFavorite> favorites, int index, string? name)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        return (uint)index < (uint)favorites.Count && ConnectionsCodec.Named(name) is { } named
            ? Replace(favorites, index, favorites[index] with { Name = named })
            : favorites;
    }

    /// <summary>The same name somewhere else: "use the current folder".</summary>
    public static IReadOnlyList<SavedFavorite> Relocate(IReadOnlyList<SavedFavorite> favorites, int index, VfsPath location)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        return (uint)index < (uint)favorites.Count ? Replace(favorites, index, favorites[index] with { Location = location }) : favorites;
    }

    public static IReadOnlyList<SavedFavorite> Remove(IReadOnlyList<SavedFavorite> favorites, int index)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        if ((uint)index >= (uint)favorites.Count)
        {
            return favorites;
        }

        var kept = new List<SavedFavorite>(favorites);
        kept.RemoveAt(index);
        return [.. kept];
    }

    private static SavedFavorite[] Replace(IReadOnlyList<SavedFavorite> favorites, int index, SavedFavorite favorite)
    {
        var changed = new SavedFavorite[favorites.Count];
        for (int i = 0; i < changed.Length; i++)
        {
            changed[i] = i == index ? favorite : favorites[i];
        }

        return changed;
    }
}
