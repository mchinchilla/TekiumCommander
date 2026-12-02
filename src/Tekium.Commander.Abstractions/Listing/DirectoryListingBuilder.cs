using System.Buffers;
using System.Text.Unicode;

namespace Tekium.Commander.Abstractions.Listing;

/// <summary>
/// Accumulates entries without allocating per entry: entries and UTF-8 names go into pooled fixed-size chunks
/// that are never copied on growth. <see cref="Build"/> transfers the chunks to a <see cref="DirectoryListing"/>;
/// disposing an unbuilt builder returns them to the pool (cancellation path). Not thread-safe.
/// </summary>
public sealed class DirectoryListingBuilder : IDisposable
{
    /// <summary>Longest accepted name in UTF-8 bytes. Every supported file system caps names well below it.</summary>
    public const int MaxNameBytes = 4096;

    internal const int EntryChunkShift = 12;
    internal const int EntryChunkSize = 1 << EntryChunkShift;
    internal const int NameChunkShift = 16;
    internal const int NameChunkSize = 1 << NameChunkShift;

    private FileEntry[][] _entryChunks = new FileEntry[4][];
    private byte[][] _nameChunks = new byte[4][];
    private int _count;
    private int _nameChunkCount;
    private int _nameUsed = NameChunkSize;
    private bool _pending;

    /// <summary>Entries added so far.</summary>
    public int Count => _count;

    /// <summary>Adds an entry whose name is already UTF-8 (the native encoding on macOS and Linux).</summary>
    /// <param name="utf8Name">Entry name, UTF-8, without terminator.</param>
    /// <param name="kind">Entry type.</param>
    /// <param name="attributes">Secondary properties.</param>
    /// <param name="size">Size in bytes.</param>
    /// <param name="lastWriteUtcTicks">Last write time, UTC ticks.</param>
    public void Add(ReadOnlySpan<byte> utf8Name, FileEntryKind kind, FileEntryAttributes attributes, long size, long lastWriteUtcTicks)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(utf8Name.Length, MaxNameBytes, nameof(utf8Name));
        Span<byte> destination = ReserveName(utf8Name.Length, out int offset);
        utf8Name.CopyTo(destination);
        AppendEntry(new FileEntry(size, lastWriteUtcTicks, offset, (ushort)utf8Name.Length, kind, attributes));
    }

    /// <summary>Adds an entry whose name is UTF-16 (the native encoding on Windows); transcoded without allocating.</summary>
    /// <param name="name">Entry name.</param>
    /// <param name="kind">Entry type.</param>
    /// <param name="attributes">Secondary properties.</param>
    /// <param name="size">Size in bytes.</param>
    /// <param name="lastWriteUtcTicks">Last write time, UTC ticks.</param>
    public void Add(ReadOnlySpan<char> name, FileEntryKind kind, FileEntryAttributes attributes, long size, long lastWriteUtcTicks)
    {
        int maxBytes = name.Length * 3;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBytes, MaxNameBytes, nameof(name));
        Span<byte> destination = ReserveName(maxBytes, out int offset);
        OperationStatus status = Utf8.FromUtf16(name, destination, out _, out int written);
        if (status != OperationStatus.Done)
        {
            throw new ArgumentException("Name could not be transcoded to UTF-8.", nameof(name));
        }

        _nameUsed -= maxBytes - written;
        AppendEntry(new FileEntry(size, lastWriteUtcTicks, offset, (ushort)written, kind, attributes));
    }

    /// <summary>Transfers the accumulated entries to a listing. The builder is empty afterwards and can be reused.</summary>
    /// <param name="path">Directory the entries belong to.</param>
    /// <returns>The listing; the caller owns it.</returns>
    public DirectoryListing Build(VfsPath path)
    {
        var listing = new DirectoryListing(path, _entryChunks, _count, _nameChunks, _nameChunkCount, _pending);
        _pending = false;
        _entryChunks = new FileEntry[4][];
        _nameChunks = new byte[4][];
        _count = 0;
        _nameChunkCount = 0;
        _nameUsed = NameChunkSize;
        return listing;
    }

    /// <summary>Returns unbuilt chunks to the pool.</summary>
    public void Dispose()
    {
        DirectoryListing.ReturnChunks(_entryChunks, _count, _nameChunks, _nameChunkCount);
        _count = 0;
        _nameChunkCount = 0;
        _nameUsed = NameChunkSize;
        _pending = false;
    }

    private Span<byte> ReserveName(int length, out int offset)
    {
        if (_nameChunkCount == 0 || NameChunkSize - _nameUsed < length)
        {
            if (_nameChunkCount == _nameChunks.Length)
            {
                Array.Resize(ref _nameChunks, _nameChunks.Length * 2);
            }

            _nameChunks[_nameChunkCount++] = ArrayPool<byte>.Shared.Rent(NameChunkSize);
            _nameUsed = 0;
        }

        offset = ((_nameChunkCount - 1) << NameChunkShift) | _nameUsed;
        Span<byte> span = _nameChunks[_nameChunkCount - 1].AsSpan(_nameUsed, length);
        _nameUsed += length;
        return span;
    }

    private void AppendEntry(in FileEntry entry)
    {
        _pending |= (entry.Attributes & FileEntryAttributes.MetadataPending) != 0;
        int chunk = _count >> EntryChunkShift;
        int slot = _count & (EntryChunkSize - 1);
        if (slot == 0)
        {
            if (chunk == _entryChunks.Length)
            {
                Array.Resize(ref _entryChunks, _entryChunks.Length * 2);
            }

            _entryChunks[chunk] = ArrayPool<FileEntry>.Shared.Rent(EntryChunkSize);
        }

        _entryChunks[chunk][slot] = entry;
        _count++;
    }
}
