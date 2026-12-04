using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>Scheme <c>tar</c>: an uncompressed tar archive as a read-only folder tree (docs/adr/0019).</summary>
internal sealed class TarFileSystem(IFileSystemLookup fileSystems) : ArchiveFileSystem<TarEntryData>(fileSystems)
{
    public const string SchemeName = "tar";

    public override string Scheme => SchemeName;

    protected override ValueTask<ArchiveParseResult<TarEntryData>> ParseAsync(IRandomAccessReadHandle archive, VfsPath root, long archiveLastWriteUtcTicks, CancellationToken cancellationToken) =>
        TarHeaders.ReadAsync(archive, root, archiveLastWriteUtcTicks, cancellationToken);

    protected override ValueTask<OpenReadResult> OpenEntryAsync(IRandomAccessReadHandle handle, VfsPath path, ArchiveIndex<TarEntryData> index, ArchiveNode<TarEntryData> node, CancellationToken cancellationToken)
    {
        if (node.Data.Unsupported)
        {
            return ValueTask.FromResult<OpenReadResult>(new Unreadable(path, UnreadableReason.Unsupported));
        }

        if (node.Size > handle.Length - node.Data.DataOffset)
        {
            return ValueTask.FromResult<OpenReadResult>(new Unreadable(path, UnreadableReason.Damaged));   // shorter since indexed
        }

#pragma warning disable CA2000 // Ownership of the reader (and the archive handle in it) passes to the caller.
        return ValueTask.FromResult<OpenReadResult>(new Opened(new TarEntryReader(handle, path, node.Data.DataOffset, node.Size)));
#pragma warning restore CA2000
    }
}
