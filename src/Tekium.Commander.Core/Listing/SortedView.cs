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

    /// <summary>Each name's sort key lead byte, by listing index: a cheap first test for typing ahead.</summary>
    private byte[] _leads;

    /// <summary>The culture the view is sorted in; typing ahead matches in it too.</summary>
    private readonly CompareInfo _compare;

    private SortedView(DecodedNames names, int[] order, byte[] leads, int count, CompareInfo compare)
    {
        _compare = compare;
        _names = names;
        _order = order;
        _leads = leads;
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
        byte[]? leads = ArrayPool<byte>.Shared.Rent(Math.Max(1, listing.Count));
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

            using (SortKeys keys = SortKeys.Create(names, order, count, listing.Count, compare, NameOptions, leads))
            {
                var comparer = new EntryComparer(listing, names, keys, spec, compare);
                ParallelSort.Sort(order, 0, folders, comparer);
                ParallelSort.Sort(order, folders, files, comparer);
            }

            var view = new SortedView(names, order, leads, count, compare);
            names = null;
            order = null;
            leads = null;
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

            if (leads is not null)
            {
                ArrayPool<byte>.Shared.Return(leads);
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

    /// <summary>
    /// How a typed prefix matches names (docs/adr/0026): case and accents ignored, as the culture defines them. In
    /// Spanish ñ is its own letter, so "n" does not find "ñu"; in English it is an n with a mark. Width and kana type
    /// count, as they do in the sort: the names' sort keys tell them apart, and the search filters on those keys.
    /// </summary>
    public const CompareOptions PrefixOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    /// <summary>Below this many rows a search runs on the calling thread: splitting it would cost more than it saves.</summary>
    private const int SerialFindLimit = 8192;

    /// <summary>
    /// The first row from <paramref name="start"/> on, wrapping around, whose name starts with <paramref name="prefix"/>
    /// in the view's culture; -1 when none does. A prefix that weighs nothing in the culture (empty, a soft hyphen, a lone combining mark)
    /// would match every name, so it matches none. No allocation per row: the names are compared as decoded.
    /// </summary>
    /// <remarks>
    /// It runs on the UI thread at every keystroke, and one culture-aware comparison costs about a microsecond: 100 000
    /// rows with no match took 80 ms on one core. Two things keep it within a frame (docs/adr/0026):
    /// <list type="bullet">
    /// <item>A name whose sort key starts with another byte than the prefix's cannot start with it: if it did, its first
    /// collation element would be the prefix's, and so would its first primary weight. Only the rest are compared.</item>
    /// <item>A large view is split into ranges in search order, compared on every core; a range stops once an earlier
    /// one has found a match.</item>
    /// </list>
    /// </remarks>
    public int FindByPrefix(ReadOnlySpan<char> prefix, int start)
    {
        CompareInfo compare = _compare;
        if (Count == 0 || compare.Compare(prefix, ReadOnlySpan<char>.Empty, PrefixOptions) == 0)
        {
            return -1;
        }

        byte lead = LeadOf(prefix, compare);
        int first = (uint)start < (uint)Count ? start : 0;
        if (Count <= SerialFindLimit)
        {
            for (int step = 0; step < Count; step++)
            {
                int row = RowAtStep(first, step);
                if (Matches(row, prefix, lead, compare))
                {
                    return row;
                }
            }

            return -1;
        }

        string wanted = prefix.ToString();
        int ranges = Environment.ProcessorCount * 4;
        int length = (Count + ranges - 1) / ranges;
        int found = int.MaxValue;   // the earliest matching step so far
        Parallel.For(0, ranges, range =>
        {
            int end = Math.Min(Count, (range + 1) * length);
            for (int step = range * length; step < end; step++)
            {
                if (step >= Volatile.Read(ref found))
                {
                    return;
                }

                if (Matches(RowAtStep(first, step), wanted, lead, compare))
                {
                    for (int seen = Volatile.Read(ref found); step < seen; seen = Volatile.Read(ref found))
                    {
                        if (Interlocked.CompareExchange(ref found, step, seen) == seen)
                        {
                            break;
                        }
                    }

                    return;
                }
            }
        });

        return found == int.MaxValue ? -1 : RowAtStep(first, found);
    }

    /// <summary>The first byte of <paramref name="prefix"/>'s sort key, made as the names' keys are.</summary>
    private static byte LeadOf(ReadOnlySpan<char> prefix, CompareInfo compare)
    {
        int length = compare.GetSortKeyLength(prefix, NameOptions);
        byte[]? rented = length > 256 ? ArrayPool<byte>.Shared.Rent(length) : null;
        Span<byte> key = rented ?? stackalloc byte[256];
        int written = compare.GetSortKey(prefix, key, NameOptions);
        byte lead = written > 0 ? key[0] : (byte)0;
        if (rented is not null)
        {
            ArrayPool<byte>.Shared.Return(rented);
        }

        return lead;
    }

    private bool Matches(int row, ReadOnlySpan<char> prefix, byte lead, CompareInfo compare)
    {
        int index = _order[row];
        return _leads[index] == lead && compare.IsPrefix(_names[index], prefix, PrefixOptions);
    }

    /// <summary>The row <paramref name="step"/> rows after <paramref name="first"/>, wrapping around.</summary>
    private int RowAtStep(int first, int step) => first + step < Count ? first + step : first + step - Count;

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
        ArrayPool<byte>.Shared.Return(_leads);
        _leads = [];
        _names.Dispose();
    }
}
