using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Archives.Blocking;
using Tekium.Commander.Plugin.Archives.Compressed;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>
/// An archive the compression library reads (7z, RAR) as a read-only folder tree (docs/adr/0043). Indexing opens the
/// archive in a session that is then kept, so the first entry read does not open it again. One file at a time, the
/// contract's default: a solid archive has to be decoded in order.
/// </summary>
internal abstract class LibraryFileSystem(IFileSystemLookup fileSystems) : ArchiveFileSystem<LibraryEntryData>(fileSystems), IAsyncDisposable
{
    private readonly IdleCache<LibrarySession> _sessions = new();

    public ValueTask DisposeAsync() => _sessions.DisposeAsync();

    /// <summary>A session that has not opened the archive yet.</summary>
    protected abstract LibrarySession NewSession();

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The boundary with the compression library, which says damaged with any exception type (docs/adr/0043 §3).")]
    protected override async ValueTask<ArchiveParseResult<LibraryEntryData>> ParseAsync(IRandomAccessReadHandle archive, VfsPath root, long archiveLastWriteUtcTicks, CancellationToken cancellationToken)
    {
        LibrarySession session = NewSession();
        List<LibraryEntry> entries;
        try
        {
            entries = await session.RunAsync(archive, session.List, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return LibraryFailure.Of(exception, root, cancellationToken) switch
            {
                BytesRead => throw new InvalidOperationException("A failure is never bytes."),
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled cancelled => cancelled,
            };
        }

        var builder = new ArchiveIndexBuilder<LibraryEntryData>(archiveLastWriteUtcTicks, DuplicateRule.FirstWins);
        foreach (LibraryEntry entry in entries)
        {
            if (entry.Kept && entry.Size >= 0)
            {
                builder.Add(entry.Key, entry.Kind, entry.Size, entry.LastWriteUtcTicks, entry.UnixMode, entry.Data);
            }
            else
            {
                builder.Reject();
            }
        }

        ArchiveIndex<LibraryEntryData> index = builder.Build(archive.Length);
        await _sessions.KeepAsync(index, session).ConfigureAwait(false);
        return new ArchiveParsed<LibraryEntryData>(index);
    }

    protected override ValueTask<OpenReadResult> OpenEntryAsync(IRandomAccessReadHandle handle, VfsPath path, ArchiveIndex<LibraryEntryData> index, ArchiveNode<LibraryEntryData> entry, CancellationToken cancellationToken)
    {
        if (entry.Data.Encrypted)
        {
            return ValueTask.FromResult<OpenReadResult>(new Unreadable(path, UnreadableReason.Encrypted));
        }

#pragma warning disable CA2000 // Ownership of the reader, and through it of the archive handle, passes to the caller.
        return ValueTask.FromResult<OpenReadResult>(new Opened(new LibraryEntryReader(handle, path, entry.Size, entry.Data, _sessions, index, NewSession)));
#pragma warning restore CA2000
    }
}
