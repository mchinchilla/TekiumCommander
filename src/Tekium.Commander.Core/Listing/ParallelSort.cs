using System.Buffers;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Sorts indices with a struct comparer: chunks sorted in parallel, then merged pairwise in parallel. The comparer must
/// define a total order (break ties by index) so the result is deterministic. Measured ~16 ms for 100 000 names with
/// precomputed sort keys on 12 cores (docs/adr/0009).
/// </summary>
internal static class ParallelSort
{
    private const int ParallelThreshold = 4096;

    /// <summary>Sorts <paramref name="items"/>[<paramref name="start"/>..<paramref name="start"/>+<paramref name="count"/>).</summary>
    public static void Sort<TComparer>(int[] items, int start, int count, TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        if (start == 0)
        {
            Sort(items, count, comparer);
            return;
        }

        int[] segment = ArrayPool<int>.Shared.Rent(Math.Max(1, count));
        items.AsSpan(start, count).CopyTo(segment);
        Sort(segment, count, comparer);
        segment.AsSpan(0, count).CopyTo(items.AsSpan(start, count));
        ArrayPool<int>.Shared.Return(segment);
    }

    public static void Sort<TComparer>(int[] items, int count, TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        int chunks = Math.Min(Environment.ProcessorCount, Math.Max(1, count / (ParallelThreshold / 2)));
        if (count < ParallelThreshold || chunks < 2)
        {
            items.AsSpan(0, count).Sort(comparer);
            return;
        }

        int size = (count + chunks - 1) / chunks;
        Parallel.For(0, chunks, chunk =>
        {
            int start = chunk * size;
            int end = Math.Min(count, start + size);
            if (start < end)
            {
                items.AsSpan(start, end - start).Sort(comparer);
            }
        });

        int[] scratch = ArrayPool<int>.Shared.Rent(count);
        int[] source = items;
        int[] target = scratch;
        for (int width = size; width < count; width *= 2)
        {
            int run = width;
            int pairs = (count + (2 * run) - 1) / (2 * run);
            int[] from = source;
            int[] to = target;
            Parallel.For(0, pairs, pair => Merge(from, to, pair * 2 * run, run, count, comparer));
            (source, target) = (target, source);
        }

        if (!ReferenceEquals(source, items))
        {
            source.AsSpan(0, count).CopyTo(items);
        }

        ArrayPool<int>.Shared.Return(scratch);
    }

    private static void Merge<TComparer>(int[] from, int[] to, int start, int run, int count, TComparer comparer)
        where TComparer : struct, IComparer<int>
    {
        int middle = Math.Min(count, start + run);
        int end = Math.Min(count, start + (2 * run));
        int a = start, b = middle, k = start;
        while (a < middle && b < end)
        {
            to[k++] = comparer.Compare(from[a], from[b]) <= 0 ? from[a++] : from[b++];
        }

        while (a < middle)
        {
            to[k++] = from[a++];
        }

        while (b < end)
        {
            to[k++] = from[b++];
        }
    }
}
