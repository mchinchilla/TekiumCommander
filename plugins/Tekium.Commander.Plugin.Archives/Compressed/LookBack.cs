namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// The last bytes a decompressor produced, so a read a little behind it (the tar index re-reading a header across the
/// end of its window, or a long name inside it) is served without inflating from the start again.
/// </summary>
internal sealed class LookBack(int capacity)
{
    private readonly byte[] _ring = new byte[capacity];
    private long _end;      // offset just after the last byte kept
    private int _count;     // bytes kept, at most capacity

    /// <summary>Keeps <paramref name="bytes"/>, which follow what is kept; only the last ones fit.</summary>
    public void Append(ReadOnlySpan<byte> bytes)
    {
        long end = _end + bytes.Length;
        if (bytes.Length > _ring.Length)
        {
            bytes = bytes[^_ring.Length..];
        }

        int start = (int)((end - bytes.Length) % _ring.Length);
        int first = Math.Min(bytes.Length, _ring.Length - start);
        bytes[..first].CopyTo(_ring.AsSpan(start));
        bytes[first..].CopyTo(_ring);
        _end = end;
        _count = (int)Math.Min(_ring.Length, (long)_count + bytes.Length);
    }

    /// <summary>Copies what is kept from <paramref name="offset"/> on into <paramref name="destination"/>.</summary>
    /// <returns>Bytes copied; 0 when <paramref name="offset"/> is not kept.</returns>
    public int CopyFrom(long offset, Span<byte> destination)
    {
        long first = _end - _count;
        if (offset < first || offset >= _end)
        {
            return 0;
        }

        int length = (int)Math.Min(destination.Length, _end - offset);
        int start = (int)(offset % _ring.Length);
        int head = Math.Min(length, _ring.Length - start);
        _ring.AsSpan(start, head).CopyTo(destination);
        _ring.AsSpan(0, length - head).CopyTo(destination[head..]);
        return length;
    }
}
