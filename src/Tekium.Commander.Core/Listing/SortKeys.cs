using System.Buffers;
using System.Globalization;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Culture sort keys for a set of names, generated in parallel (one ICU call per name instead of one per comparison)
/// and compared as bytes. Keys live in per-worker pooled buffers that grow when a chunk needs more room.
/// </summary>
internal sealed class SortKeys : IDisposable
{
    private const int InitialBytesPerName = 48;
    private const int ParallelThreshold = 2048;

    private readonly byte[][] _buffers;
    private readonly KeyRef[] _refs;

    private SortKeys(byte[][] buffers, KeyRef[] refs)
    {
        _buffers = buffers;
        _refs = refs;
    }

    /// <summary>Builds keys for the listing indices in <paramref name="indices"/>[0..<paramref name="count"/>).</summary>
    /// <param name="names">The decoded names, by listing index.</param>
    /// <param name="indices">Listing indices of the names to key.</param>
    /// <param name="count">How many of <paramref name="indices"/> to key.</param>
    /// <param name="listingCount">Entries in the listing.</param>
    /// <param name="compare">The culture's comparison.</param>
    /// <param name="options">The comparison options the keys encode.</param>
    /// <param name="leads">
    /// Receives each key's first byte at its listing index, 0 for an empty key: the first primary weight's lead byte,
    /// which typing ahead uses to skip names that cannot match (docs/adr/0026).
    /// </param>
    public static SortKeys Create(DecodedNames names, int[] indices, int count, int listingCount, CompareInfo compare, CompareOptions options, byte[] leads)
    {
        var refs = ArrayPool<KeyRef>.Shared.Rent(Math.Max(1, listingCount));
        int chunks = count < ParallelThreshold ? 1 : Math.Min(Environment.ProcessorCount, count / (ParallelThreshold / 2));
        int size = (count + chunks - 1) / Math.Max(1, chunks);
        var buffers = new byte[Math.Max(1, chunks)][];
        Parallel.For(0, Math.Max(1, chunks), chunk =>
        {
            int start = chunk * size;
            int end = Math.Min(count, start + size);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Max(64, (end - start) * InitialBytesPerName));
            int used = 0;
            for (int i = start; i < end; i++)
            {
                int index = indices[i];
                ReadOnlySpan<char> name = names[index];
                int needed = compare.GetSortKeyLength(name, options);
                if (buffer.Length - used < needed)
                {
                    byte[] larger = ArrayPool<byte>.Shared.Rent(Math.Max(buffer.Length * 2, used + needed));
                    buffer.AsSpan(0, used).CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }

                int written = compare.GetSortKey(name, buffer.AsSpan(used), options);
                refs[index] = new KeyRef(chunk, used, written);
                leads[index] = written > 0 ? buffer[used] : (byte)0;
                used += written;
            }

            buffers[chunk] = buffer;
        });

        return new SortKeys(buffers, refs);
    }

    public int Compare(int x, int y)
    {
        KeyRef a = _refs[x];
        KeyRef b = _refs[y];
        return _buffers[a.Buffer].AsSpan(a.Offset, a.Length).SequenceCompareTo(_buffers[b.Buffer].AsSpan(b.Offset, b.Length));
    }

    public void Dispose()
    {
        foreach (byte[] buffer in _buffers)
        {
            if (buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        ArrayPool<KeyRef>.Shared.Return(_refs);
    }

    private readonly record struct KeyRef(int Buffer, int Offset, int Length);
}
