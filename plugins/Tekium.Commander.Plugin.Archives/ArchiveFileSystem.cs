using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>
/// An archive as a read-only folder tree (docs/adr/0017). Paths carry the archive in <see cref="VfsPath.Container"/>;
/// the archive is read through whichever provider holds it, resolved on every call and never kept (docs/adr/0016).
/// Each format supplies how to index the archive and how to read one entry; listing, stat and the index cache are
/// shared.
/// </summary>
/// <typeparam name="T">The format's per-entry data.</typeparam>
internal abstract class ArchiveFileSystem<T>(IFileSystemLookup fileSystems) : IFileSystemProvider
    where T : struct
{
    private readonly ArchiveIndexCache<T> _indexes = new(capacity: 8);

    public abstract string Scheme { get; }

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    public async ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        ArchiveResult<T> archive = await OpenArchiveAsync(path, forContent: false, cancellationToken).ConfigureAwait(false);
        if (archive.Value is not ArchiveOpened<T> { Index: var index })
        {
            return archive switch
            {
                ArchiveOpened<T> => throw new InvalidOperationException("Handled above."),
                NotFound notFound => notFound,
                NotAFile => new NotFound(path),
                Denied denied => denied,
                Locked => new Denied(path),   // listing has no "in use"; the archive cannot be read either way
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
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
            ref readonly ArchiveNode<T> entry = ref index[child];
            ReadOnlySpan<byte> name = index.Name(child);
            FileEntryAttributes attributes = name[0] == (byte)'.' ? FileEntryAttributes.Hidden : FileEntryAttributes.None;
            builder.Add(name, entry.Kind, attributes, entry.Size, entry.LastWriteUtcTicks);
        }

        return new Listed(builder.Build(path));
    }

    public async ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken)
    {
        ArchiveResult<T> archive = await OpenArchiveAsync(path, forContent: false, cancellationToken).ConfigureAwait(false);
        if (archive.Value is not ArchiveOpened<T> { Index: var index })
        {
            return archive switch
            {
                ArchiveOpened<T> => throw new InvalidOperationException("Handled above."),
                NotFound notFound => notFound,
                NotAFile => new NotFound(path),
                Denied denied => denied,
                Locked => new Denied(path),
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        if (!index.TryFind(path.Path, out int node))
        {
            return new NotFound(path);
        }

        ref readonly ArchiveNode<T> entry = ref index[node];
        FileEntryAttributes attributes = node != ArchiveIndex<T>.Root && index.Name(node)[0] == (byte)'.' ? FileEntryAttributes.Hidden : FileEntryAttributes.None;
        return new Found(new EntrySnapshot(path, entry.Kind, attributes | FileEntryAttributes.ReadOnly, entry.Size, entry.LastWriteUtcTicks, entry.UnixMode, null));
    }

    public async ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        ArchiveResult<T> archive = await OpenArchiveAsync(path, forContent: true, cancellationToken).ConfigureAwait(false);
        if (archive.Value is not ArchiveOpened<T> { Index: var index, Handle: { } handle })
        {
            return archive switch
            {
                ArchiveOpened<T> => throw new InvalidOperationException("Opened for content without a handle."),
                NotFound notFound => notFound,
                NotAFile => new NotFound(path),
                Denied denied => denied,
                Locked locked => locked,
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        OpenReadResult result;
        if (!index.TryFind(path.Path, out int node))
        {
            result = new NotFound(path);
        }
        else if (index[node].Kind != FileEntryKind.File)
        {
            result = new NotAFile(path);   // a folder, or a link: links are listed, never followed or read
        }
        else
        {
            result = await OpenEntryAsync(handle, path, index, index[node], cancellationToken).ConfigureAwait(false);
        }

        if (result.Value is not Opened)
        {
            await handle.DisposeAsync().ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Indexes the archive. Anything that does not add up is <see cref="UnreadableReason.Damaged"/>, never an exception.</summary>
    /// <param name="archive">The archive, readable at any offset.</param>
    /// <param name="root">The archive's root, for results.</param>
    /// <param name="archiveLastWriteUtcTicks">The archive file's time, for entries without one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    protected abstract ValueTask<ArchiveParseResult<T>> ParseAsync(IRandomAccessReadHandle archive, VfsPath root, long archiveLastWriteUtcTicks, CancellationToken cancellationToken);

    /// <summary>
    /// A reader for one file's content. On <see cref="Opened"/> the reader owns <paramref name="archive"/>; on anything
    /// else the caller disposes it.
    /// </summary>
    /// <param name="archive">The archive, readable at any offset.</param>
    /// <param name="path">The entry's path, for results.</param>
    /// <param name="index">The index the entry is in: a new one whenever the archive changed.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    protected abstract ValueTask<OpenReadResult> OpenEntryAsync(IRandomAccessReadHandle archive, VfsPath path, ArchiveIndex<T> index, ArchiveNode<T> entry, CancellationToken cancellationToken);

    /// <summary>
    /// The archive's index, read again whenever the archive file changed. With <paramref name="forContent"/>, also an
    /// open handle on the archive that the caller then owns.
    /// </summary>
    private async ValueTask<ArchiveResult<T>> OpenArchiveAsync(VfsPath path, bool forContent, CancellationToken cancellationToken)
    {
        VfsPath file = path.Container?.File ?? throw new ArgumentException($"An archive path names its archive: {path}", nameof(path));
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
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        if (archiveEntry.Kind == FileEntryKind.Directory)
        {
            return new NotAFile(path);
        }

        var stamp = new ArchiveStamp(archiveEntry.Size, archiveEntry.LastWriteUtcTicks, archiveEntry.Identity);
        if (!forContent && _indexes.TryGet(file, stamp, out ArchiveIndex<T>? known))
        {
            return new ArchiveOpened<T>(known, null);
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
                Unavailable unavailable => unavailable,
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

        if (!_indexes.TryGet(file, stamp, out ArchiveIndex<T>? index) || index.ArchiveLength != random.Length)
        {
            ArchiveParseResult<T> parsed = await ParseAsync(random, VfsPath.Inside(file, Scheme), archiveEntry.LastWriteUtcTicks, cancellationToken).ConfigureAwait(false);
            if (parsed.Value is not ArchiveParsed<T> { Index: var read })
            {
                await random.DisposeAsync().ConfigureAwait(false);
                return parsed switch
                {
                    ArchiveParsed<T> => throw new InvalidOperationException("Handled above."),
                    Unreadable unreadable => unreadable,
                    Unavailable unavailable => unavailable,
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
            return new ArchiveOpened<T>(index, random);
        }

        await random.DisposeAsync().ConfigureAwait(false);
        return new ArchiveOpened<T>(index, null);
    }
}
