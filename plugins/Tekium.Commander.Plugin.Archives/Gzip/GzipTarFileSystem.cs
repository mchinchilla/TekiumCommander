using System.Runtime.CompilerServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Archives.Tar;

namespace Tekium.Commander.Plugin.Archives.Gzip;

/// <summary>
/// Scheme <c>targz</c>: a gzip-compressed tar (<c>.tar.gz</c>, <c>.tgz</c>) as a read-only folder tree
/// (docs/adr/0042 §4). Gzip has no random access: the index inflates the whole archive once, checking its CRC; reading
/// entries inflates forward from where the last read stopped, so copying them all in archive order inflates it once
/// more, never once per entry. One file at a time, the contract's default: two at once would each inflate from the start.
/// </summary>
internal sealed class GzipTarFileSystem(IFileSystemLookup fileSystems) : ArchiveFileSystem<TarEntryData>(fileSystems), IAsyncDisposable
{
    public const string SchemeName = "targz";

    private readonly InflaterCache _inflaters = new();
    private long _inflated;

    public override string Scheme => SchemeName;

    /// <summary>Bytes inflated since this provider was made, for tests: unpacking must not inflate per entry.</summary>
    public long Inflated => Interlocked.Read(ref _inflated);

    public ValueTask DisposeAsync() => _inflaters.DisposeAsync();

    protected override async ValueTask<ArchiveParseResult<TarEntryData>> ParseAsync(IRandomAccessReadHandle archive, VfsPath root, long archiveLastWriteUtcTicks, CancellationToken cancellationToken)
    {
        var inflated = new InflatedHandle(archive, ownsArchive: false, root, cache: null, index: null, Count);
        await using ConfiguredAsyncDisposable disposing = inflated.ConfigureAwait(false);
        ArchiveParseResult<TarEntryData> parsed = await TarHeaders.ReadAsync(inflated, root, archiveLastWriteUtcTicks, cancellationToken, archive.Length).ConfigureAwait(false);
        if (parsed.Value is not ArchiveParsed<TarEntryData>)
        {
            return parsed;
        }

        return await inflated.DrainAsync(cancellationToken).ConfigureAwait(false) switch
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
        var inflated = new InflatedHandle(handle, ownsArchive: true, path, _inflaters, index, Count);
        return ValueTask.FromResult<OpenReadResult>(new Opened(new TarEntryReader(inflated, path, node.Data.DataOffset, node.Size)));
#pragma warning restore CA2000
    }

    private void Count(long bytes) => Interlocked.Add(ref _inflated, bytes);
}
