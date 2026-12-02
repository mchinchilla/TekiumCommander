using System.Buffers.Binary;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// Scheme <c>zip</c>: a zip archive as a read-only folder tree (docs/adr/0017). Paths carry the archive in
/// <see cref="VfsPath.Container"/>; the archive is read through whichever provider holds it, resolved on every call
/// and never kept (docs/adr/0016).
/// </summary>
internal sealed class ZipFileSystem(IFileSystemLookup fileSystems) : IFileSystemProvider
{
    public const string SchemeName = "zip";

    private const uint LocalSignature = 0x04034b50;
    private const int LocalHeaderLength = 30;
    private const ushort Stored = 0;
    private const ushort Deflated = 8;
    private const ushort AesEncrypted = 99;

    private readonly ZipIndexCache _indexes = new(capacity: 8);

    public string Scheme => SchemeName;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    public async ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        ArchiveResult archive = await OpenArchiveAsync(path, forContent: false, cancellationToken).ConfigureAwait(false);
        if (archive.Value is not ArchiveOpened { Index: var index })
        {
            return archive switch
            {
                ArchiveOpened => throw new InvalidOperationException("Handled above."),
                NotFound notFound => notFound,
                NotAFile => new NotFound(path),
                Denied denied => denied,
                Locked => new Denied(path),   // listing has no "in use"; the archive cannot be read either way
                Unreadable unreadable => unreadable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        if (!index.TryFind(path.Path, out int node))
        {
            return new NotFound(path);
        }

        if (index[node].Kind != FileEntryKind.Directory)
        {
            return new NotADirectory(path);
        }

        using var builder = new DirectoryListingBuilder();
        foreach (int child in index.ChildrenOf(node))
        {
            ref readonly ZipNode entry = ref index[child];
            ReadOnlySpan<byte> name = index.Name(child);
            FileEntryAttributes attributes = name[0] == (byte)'.' ? FileEntryAttributes.Hidden : FileEntryAttributes.None;
            builder.Add(name, entry.Kind, attributes, entry.Size, entry.LastWriteUtcTicks);
        }

        return new Listed(builder.Build(path));
    }

    public async ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken)
    {
        ArchiveResult archive = await OpenArchiveAsync(path, forContent: false, cancellationToken).ConfigureAwait(false);
        if (archive.Value is not ArchiveOpened { Index: var index })
        {
            return archive switch
            {
                ArchiveOpened => throw new InvalidOperationException("Handled above."),
                NotFound notFound => notFound,
                NotAFile => new NotFound(path),
                Denied denied => denied,
                Locked => new Denied(path),
                Unreadable unreadable => unreadable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        if (!index.TryFind(path.Path, out int node))
        {
            return new NotFound(path);
        }

        ref readonly ZipNode entry = ref index[node];
        FileEntryAttributes attributes = node != ZipIndex.Root && index.Name(node)[0] == (byte)'.' ? FileEntryAttributes.Hidden : FileEntryAttributes.None;
        return new Found(new EntrySnapshot(path, entry.Kind, attributes | FileEntryAttributes.ReadOnly, entry.Size, entry.LastWriteUtcTicks, entry.UnixMode, null));
    }

    public async ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        ArchiveResult archive = await OpenArchiveAsync(path, forContent: true, cancellationToken).ConfigureAwait(false);
        if (archive.Value is not ArchiveOpened { Index: var index, Handle: { } handle })
        {
            return archive switch
            {
                ArchiveOpened => throw new InvalidOperationException("Opened for content without a handle."),
                NotFound notFound => notFound,
                NotAFile => new NotFound(path),
                Denied denied => denied,
                Locked locked => locked,
                Unreadable unreadable => unreadable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        OpenReadResult result = await OpenEntryAsync(index, handle, path, cancellationToken).ConfigureAwait(false);
        if (result.Value is not Opened)
        {
            await handle.DisposeAsync().ConfigureAwait(false);
        }

        return result;
    }

    private static async ValueTask<OpenReadResult> OpenEntryAsync(ZipIndex index, IRandomAccessReadHandle handle, VfsPath path, CancellationToken cancellationToken)
    {
        if (!index.TryFind(path.Path, out int node))
        {
            return new NotFound(path);
        }

        ZipNode entry = index[node];
        if (entry.Kind == FileEntryKind.Directory)
        {
            return new NotAFile(path);
        }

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
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        long dataStart = entry.LocalHeaderOffset + LocalHeaderLength
            + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26))
            + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28));
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalSignature || dataStart + entry.CompressedSize > handle.Length)
        {
            return new Unreadable(path, UnreadableReason.Damaged);
        }

        if (entry.Method == Stored && entry.CompressedSize != entry.Size)
        {
            return new Unreadable(path, UnreadableReason.Damaged);
        }

#pragma warning disable CA2000 // Ownership of the reader (and the archive handle in it) passes to the caller.
        return new Opened(new ZipEntryReader(handle, path, entry, dataStart));
#pragma warning restore CA2000
    }

    /// <summary>
    /// The archive's index, read again whenever the archive file changed. With <paramref name="forContent"/>, also an
    /// open handle on the archive that the caller then owns.
    /// </summary>
    private async ValueTask<ArchiveResult> OpenArchiveAsync(VfsPath path, bool forContent, CancellationToken cancellationToken)
    {
        VfsPath file = path.Container?.File ?? throw new ArgumentException($"A zip path names its archive: {path}", nameof(path));
        if (!fileSystems.TryGet(file.Scheme, out IFileSystemProvider? holder))
        {
            return new NotFound(path);   // whatever held the archive is gone (unloaded)
        }

        StatResult stat = await holder.StatAsync(file, cancellationToken).ConfigureAwait(false);
        if (stat.Value is not Found { Entry: var archiveEntry })
        {
            return stat switch
            {
                Found => throw new InvalidOperationException("Handled above."),
                NotFound => new NotFound(path),
                Denied => new Denied(path),
                Unreadable unreadable => unreadable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        if (archiveEntry.Kind == FileEntryKind.Directory)
        {
            return new NotAFile(path);
        }

        var stamp = new ArchiveStamp(archiveEntry.Size, archiveEntry.LastWriteUtcTicks, archiveEntry.Identity);
        if (!forContent && _indexes.TryGet(file, stamp, out ZipIndex? known))
        {
            return new ArchiveOpened(known, null);
        }

        OpenReadResult opened = await holder.OpenReadAsync(file, cancellationToken).ConfigureAwait(false);
        if (opened.Value is not Opened { Handle: var handle })
        {
            return opened switch
            {
                Opened => throw new InvalidOperationException("Handled above."),
                NotFound => new NotFound(path),
                NotAFile => new NotAFile(path),
                Denied => new Denied(path),
                Locked locked => locked,
                Unreadable unreadable => unreadable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        if (handle is not IRandomAccessReadHandle random)
        {
            // An archive inside a compressed entry: its reader is sequential (docs/adr/0016).
            await handle.DisposeAsync().ConfigureAwait(false);
            return new Unreadable(path, UnreadableReason.Unsupported);
        }

        if (!_indexes.TryGet(file, stamp, out ZipIndex? index) || index.ArchiveLength != random.Length)
        {
            ZipParseResult parsed = await ZipCentralDirectory.ReadAsync(random, VfsPath.Inside(file, SchemeName), archiveEntry.LastWriteUtcTicks, cancellationToken).ConfigureAwait(false);
            if (parsed.Value is not Parsed { Index: var read })
            {
                await random.DisposeAsync().ConfigureAwait(false);
                return parsed switch
                {
                    Parsed => throw new InvalidOperationException("Handled above."),
                    Unreadable unreadable => unreadable,
                    Failed failed => failed,
                    Cancelled cancelled => cancelled,
                };
            }

            index = read;
            if (read.ArchiveLength == stamp.Size)
            {
                _indexes.Store(file, stamp, read);
            }
        }

        if (forContent)
        {
            return new ArchiveOpened(index, random);
        }

        await random.DisposeAsync().ConfigureAwait(false);
        return new ArchiveOpened(index, null);
    }
}
