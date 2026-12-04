using System.Runtime.CompilerServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Archives.Tar;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// A compressed tar (<c>.tar.gz</c>, <c>.tar.bz2</c>, <c>.tar.xz</c>) as a read-only folder tree (docs/adr/0042 §4,
/// 0043 §4). None of them has random access: the index decodes the whole archive once, through every check the format
/// has; reading entries decodes forward from where the last read stopped, so copying them all in archive order decodes
/// it once more, never once per entry. One file at a time, the contract's default: two at once would each decode from
/// the start.
/// </summary>
/// <param name="fileSystems">Where the archives themselves are read.</param>
/// <param name="scheme">This provider's scheme.</param>
/// <param name="newDecoder">Makes a decompressor at the start of the archive.</param>
internal sealed class CompressedTarFileSystem(IFileSystemLookup fileSystems, string scheme, Func<IDecoder> newDecoder)
    : ArchiveFileSystem<TarEntryData>(fileSystems), IAsyncDisposable
{
    /// <summary>gzip-compressed tar.</summary>
    public const string GzipScheme = "targz";

    /// <summary>bzip2-compressed tar.</summary>
    public const string Bzip2Scheme = "tarbz2";

    /// <summary>xz-compressed tar.</summary>
    public const string XzScheme = "tarxz";

    private readonly IdleCache<DecodeCursor> _cursors = new();
    private long _decoded;

    public override string Scheme => scheme;

    /// <summary>Bytes decoded since this provider was made, for tests: unpacking must not decode per entry.</summary>
    public long Decoded => Interlocked.Read(ref _decoded);

    public ValueTask DisposeAsync() => _cursors.DisposeAsync();

    protected override async ValueTask<ArchiveParseResult<TarEntryData>> ParseAsync(IRandomAccessReadHandle archive, VfsPath root, long archiveLastWriteUtcTicks, CancellationToken cancellationToken)
    {
        var decoded = new DecodedHandle(archive, ownsArchive: false, root, cache: null, index: null, NewCursor);
        await using ConfiguredAsyncDisposable disposing = decoded.ConfigureAwait(false);
        ArchiveParseResult<TarEntryData> parsed = await TarHeaders.ReadAsync(decoded, root, archiveLastWriteUtcTicks, cancellationToken, archive.Length).ConfigureAwait(false);
        if (parsed.Value is not ArchiveParsed<TarEntryData>)
        {
            return parsed;
        }

        return await decoded.DrainAsync(cancellationToken).ConfigureAwait(false) switch
        {
            BytesRead => parsed,
            Unreadable unreadable => unreadable,
            Unavailable unavailable => unavailable,
            Failed failed => failed,
            Cancelled cancelled => cancelled,
        };
    }

    protected override ValueTask<OpenReadResult> OpenEntryAsync(IRandomAccessReadHandle handle, VfsPath path, ArchiveIndex<TarEntryData> index, ArchiveNode<TarEntryData> node, CancellationToken cancellationToken)
    {
        if (node.Data.Unsupported)
        {
            return ValueTask.FromResult<OpenReadResult>(new Unreadable(path, UnreadableReason.Unsupported));
        }

#pragma warning disable CA2000 // Ownership of the reader, and through it of the archive handle, passes to the caller.
        var decoded = new DecodedHandle(handle, ownsArchive: true, path, _cursors, index, NewCursor);
        return ValueTask.FromResult<OpenReadResult>(new Opened(new TarEntryReader(decoded, path, node.Data.DataOffset, node.Size)));
#pragma warning restore CA2000
    }

    private DecodeCursor NewCursor() => new(newDecoder(), Count);

    private void Count(long bytes) => Interlocked.Add(ref _decoded, bytes);
}
