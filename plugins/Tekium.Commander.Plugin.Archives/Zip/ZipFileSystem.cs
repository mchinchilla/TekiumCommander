using System.Buffers.Binary;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>Scheme <c>zip</c>: a zip archive as a read-only folder tree (docs/adr/0017).</summary>
internal sealed class ZipFileSystem(IFileSystemLookup fileSystems) : ArchiveFileSystem<ZipEntryData>(fileSystems)
{
    public const string SchemeName = "zip";

    private const uint LocalSignature = 0x04034b50;
    private const int LocalHeaderLength = 30;
    private const ushort Stored = 0;
    private const ushort Deflated = 8;
    private const ushort AesEncrypted = 99;

    public override string Scheme => SchemeName;

    protected override ValueTask<ArchiveParseResult<ZipEntryData>> ParseAsync(IRandomAccessReadHandle archive, VfsPath root, long archiveLastWriteUtcTicks, CancellationToken cancellationToken) =>
        ZipCentralDirectory.ReadAsync(archive, root, archiveLastWriteUtcTicks, cancellationToken);

    protected override async ValueTask<OpenReadResult> OpenEntryAsync(IRandomAccessReadHandle handle, VfsPath path, ArchiveIndex<ZipEntryData> index, ArchiveNode<ZipEntryData> node, CancellationToken cancellationToken)
    {
        ZipEntryData entry = node.Data;
        if (entry.IsEncrypted || entry.Method == AesEncrypted)
        {
            return new Unreadable(path, UnreadableReason.Encrypted);
        }

        if (entry.Method is not (Stored or Deflated))
        {
            return new Unreadable(path, UnreadableReason.Unsupported);
        }

        // The local header repeats the name and has its own extra field; only their lengths matter here.
        byte[] header = new byte[LocalHeaderLength];
        ReadResult read = await ExactRead.AtAsync(handle, entry.LocalHeaderOffset, header, cancellationToken).ConfigureAwait(false);
        if (read.Value is not BytesRead { Count: LocalHeaderLength })
        {
            return read switch
            {
                BytesRead => new Unreadable(path, UnreadableReason.Damaged),
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        long dataStart = entry.LocalHeaderOffset + LocalHeaderLength
            + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26))
            + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28));
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalSignature || entry.CompressedSize > handle.Length - dataStart)
        {
            return new Unreadable(path, UnreadableReason.Damaged);
        }

        if (entry.Method == Stored && entry.CompressedSize != node.Size)
        {
            return new Unreadable(path, UnreadableReason.Damaged);
        }

#pragma warning disable CA2000 // Ownership of the reader (and the archive handle in it) passes to the caller.
        return new Opened(new ZipEntryReader(handle, path, node.Size, entry, dataStart));
#pragma warning restore CA2000
    }
}
