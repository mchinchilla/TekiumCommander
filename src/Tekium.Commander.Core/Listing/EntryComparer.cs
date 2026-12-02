using System.Globalization;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Total order within one group (folders or files; <see cref="SortedView"/> partitions them first, so comparisons
/// never look at the kind): the sort column, then the name (ascending unless the column is the name itself), then the
/// listing index. A struct so <see cref="ParallelSort"/> stays monomorphic.
/// </summary>
internal readonly struct EntryComparer(
    DirectoryListing listing, DecodedNames names, SortKeys keys, SortSpec spec, CompareInfo compare) : IComparer<int>
{
    public int Compare(int x, int y)
    {
        int result = spec.Column switch
        {
            SortColumn.Name => keys.Compare(x, y),
            SortColumn.Extension => compare.Compare(names.ExtensionOf(x), names.ExtensionOf(y), CompareOptions.IgnoreCase),
            SortColumn.Size => listing[x].Size.CompareTo(listing[y].Size),
            SortColumn.Modified => listing[x].LastWriteUtcTicks.CompareTo(listing[y].LastWriteUtcTicks),
            _ => 0,
        };

        if (spec.Descending)
        {
            result = -result;
        }

        if (result == 0 && spec.Column != SortColumn.Name)
        {
            result = keys.Compare(x, y);
        }

        return result != 0 ? result : x.CompareTo(y);
    }
}
