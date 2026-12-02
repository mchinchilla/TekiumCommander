using System.Buffers;
using System.Globalization;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// The rows a panel shows: a filtered, ordered permutation of a <see cref="DirectoryListing"/>. Maps view index to
/// listing index; the listing itself is untouched and still owned by the panel. Pooled; dispose it.
/// </summary>
internal sealed class SortedView : IDisposable
{
    /// <summary>Name ordering: case-insensitive and natural (<c>file2</c> before <c>file10</c>), like the OS file managers.</summary>
    public const CompareOptions NameOptions = CompareOptions.IgnoreCase | CompareOptions.NumericOrdering;

    private readonly DecodedNames _names;
    private int[] _order;

    private SortedView(DecodedNames names, int[] order, int count)
    {
        _names = names;
        _order = order;
        Count = count;
    }

    public int Count { get; }

    public static SortedView Create(DirectoryListing listing, SortSpec spec, ViewFilter filter, CompareInfo compare)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(compare);

        DecodedNames? names = new(listing);
        int[]? order = ArrayPool<int>.Shared.Rent(Math.Max(1, listing.Count));
        try
        {
            // Filter and partition in one pass: folders from the front, files from the back (reversed, fixed below),
            // so each group sorts on its own and comparisons never need the entry kind.
            int folders = 0;
            int back = listing.Count;
            for (int i = 0; i < listing.Count; i++)
            {
                ref readonly FileEntry entry = ref listing[i];
                if (!filter.ShowHidden && (entry.Attributes & FileEntryAttributes.Hidden) != 0)
                {
                    continue;
                }

                if (entry.IsDirectory)
                {
                    order[folders++] = i;
                }
                else if (filter.Pattern.Matches(names[i]))
                {
                    order[--back] = i;
                }
            }

            int files = listing.Count - back;
            order.AsSpan(back, files).Reverse();
            order.AsSpan(back, files).CopyTo(order.AsSpan(folders));
            int count = folders + files;

            using (SortKeys keys = SortKeys.Create(names, order, count, listing.Count, compare, NameOptions))
            {
                var comparer = new EntryComparer(listing, names, keys, spec, compare);
                ParallelSort.Sort(order, 0, folders, comparer);
                ParallelSort.Sort(order, folders, files, comparer);
            }

            var view = new SortedView(names, order, count);
            names = null;
            order = null;
            return view;
        }
        finally
        {
            // Only reached with non-null values when sorting failed, which is a bug: still return pooled memory.
            names?.Dispose();
            if (order is not null)
            {
                ArrayPool<int>.Shared.Return(order);
            }
        }
    }

    /// <summary>Listing index of the row at <paramref name="viewIndex"/>.</summary>
    public int ListingIndex(int viewIndex)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)viewIndex, (uint)Count, nameof(viewIndex));
        return _order[viewIndex];
    }

    /// <summary>The name at a view position, as decoded for sorting: no string is created.</summary>
    public ReadOnlySpan<char> NameAt(int viewIndex)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)viewIndex, (uint)Count, nameof(viewIndex));
        return _names[_order[viewIndex]];
    }

    /// <summary>Row showing <paramref name="name"/> (exact, ordinal), or -1. Used to keep the cursor on the folder just left.</summary>
    public int IndexOfName(string name)
    {
        for (int i = 0; i < Count; i++)
        {
            if (_names[_order[i]].SequenceEqual(name))
            {
                return i;
            }
        }

        return -1;
    }

    public void Dispose()
    {
        if (_order.Length == 0)
        {
            return;
        }

        ArrayPool<int>.Shared.Return(_order);
        _order = [];
        _names.Dispose();
    }
}
