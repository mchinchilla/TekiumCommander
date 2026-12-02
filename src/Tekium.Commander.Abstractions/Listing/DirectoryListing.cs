using System.Buffers;
using System.Text;

namespace Tekium.Commander.Abstractions.Listing;

/// <summary>
/// The entries of one directory, in provider order, backed by pooled chunks. Indexed and flat, so a virtualized
/// panel reads only the rows it shows. Whoever receives it owns it and must dispose it; after disposal every access
/// is a bug and throws. Not thread-safe.
/// </summary>
public sealed class DirectoryListing : IDisposable
{
    private FileEntry[][]? _entryChunks;
    private byte[][]? _nameChunks;
    private readonly int _nameChunkCount;

    internal DirectoryListing(VfsPath path, FileEntry[][] entryChunks, int count, byte[][] nameChunks, int nameChunkCount, bool hasPendingMetadata)
    {
        Path = path;
        Count = count;
        HasPendingMetadata = hasPendingMetadata;
        _entryChunks = entryChunks;
        _nameChunks = nameChunks;
        _nameChunkCount = nameChunkCount;
    }

    /// <summary>Directory these entries belong to.</summary>
    public VfsPath Path { get; }

    /// <summary>Number of entries.</summary>
    public int Count { get; }

    /// <summary>Some entry carries <see cref="FileEntryAttributes.MetadataPending"/>: a names-only first look.</summary>
    public bool HasPendingMetadata { get; }

    /// <summary>Entry at <paramref name="index"/>.</summary>
    /// <param name="index">Zero-based index, provider order.</param>
    public ref readonly FileEntry this[int index]
    {
        get
        {
            FileEntry[][] chunks = EntryChunks();
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count, nameof(index));
            return ref chunks[index >> DirectoryListingBuilder.EntryChunkShift][index & (DirectoryListingBuilder.EntryChunkSize - 1)];
        }
    }

    /// <summary>Name of the entry at <paramref name="index"/>, UTF-8, without allocating.</summary>
    /// <param name="index">Zero-based index.</param>
    /// <returns>A view valid until the listing is disposed.</returns>
    public ReadOnlySpan<byte> GetNameUtf8(int index)
    {
        ref readonly FileEntry entry = ref this[index];
        byte[][] names = _nameChunks!;
        int offset = entry.NameOffset;
        return names[offset >> DirectoryListingBuilder.NameChunkShift]
            .AsSpan(offset & (DirectoryListingBuilder.NameChunkSize - 1), entry.NameLength);
    }

    /// <summary>Name of the entry at <paramref name="index"/> as a string. Allocates: use for visible rows only.</summary>
    /// <param name="index">Zero-based index.</param>
    /// <returns>The decoded name.</returns>
    public string GetName(int index) => Encoding.UTF8.GetString(GetNameUtf8(index));

    /// <summary>Returns the chunks to the pool.</summary>
    public void Dispose()
    {
        if (_entryChunks is null)
        {
            return;
        }

        ReturnChunks(_entryChunks, Count, _nameChunks!, _nameChunkCount);
        _entryChunks = null;
        _nameChunks = null;
    }

    internal static void ReturnChunks(FileEntry[][] entryChunks, int count, byte[][] nameChunks, int nameChunkCount)
    {
        int entryChunkCount = (count + DirectoryListingBuilder.EntryChunkSize - 1) >> DirectoryListingBuilder.EntryChunkShift;
        for (int i = 0; i < entryChunkCount; i++)
        {
            ArrayPool<FileEntry>.Shared.Return(entryChunks[i]);
            entryChunks[i] = null!;
        }

        for (int i = 0; i < nameChunkCount; i++)
        {
            ArrayPool<byte>.Shared.Return(nameChunks[i]);
            nameChunks[i] = null!;
        }
    }

    private FileEntry[][] EntryChunks()
    {
        ObjectDisposedException.ThrowIf(_entryChunks is null, this);
        return _entryChunks;
    }
}
