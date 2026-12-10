using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.Operations.Search;

/// <summary>
/// What a search found, kept to show as a folder (docs/adr/0060): the entries, each named by its whole path as the user
/// reads it, since two folders may each hold a "b.zip".
/// </summary>
internal sealed class FoundList
{
    private readonly Dictionary<string, VfsPath> _byName;

    /// <param name="title">What was searched for, as typed: the tab shows it.</param>
    /// <param name="origin">The folder the search started in: where ".." and a restored tab go.</param>
    /// <param name="items">The entries found, in the order to keep.</param>
    public FoundList(string title, VfsPath origin, IReadOnlyList<VfsPath> items)
    {
        Title = title;
        Origin = origin;
        // Places that overlap ("/top;/top/src") find the same entry twice: listed once, or two rows would share a name
        // and a copy would get the same source twice.
        var unique = new List<VfsPath>(items.Count);
        _byName = new Dictionary<string, VfsPath>(items.Count, StringComparer.Ordinal);
        foreach (VfsPath item in items)
        {
            if (_byName.TryAdd(NameOf(item), item))
            {
                unique.Add(item);
            }
        }

        Items = unique;
    }

    public string Title { get; }

    public VfsPath Origin { get; }

    public IReadOnlyList<VfsPath> Items { get; }

    /// <summary>The name an entry lists under: its address as the path bar would show it.</summary>
    public static string NameOf(VfsPath item) => VfsPaths.Display(item);

    /// <summary>The entry listed as <paramref name="name"/>.</summary>
    public bool TryResolve(string name, [NotNullWhen(true)] out VfsPath? path)
    {
        if (_byName.TryGetValue(name, out VfsPath found))
        {
            path = found;
            return true;
        }

        path = null;
        return false;
    }
}
