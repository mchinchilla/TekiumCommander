using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Abstractions.FileSystem;

/// <summary>
/// A provider that can change what it serves (docs/adr/0013). Optional: a read-only provider (an archive opened for
/// browsing) implements only <see cref="IFileSystemProvider"/> and the UI does not offer writes onto it; nothing throws
/// <see cref="NotSupportedException"/>. Every method changes one entry; recursion and conflicts are the caller's.
/// </summary>
public interface IWritableFileSystemProvider : IFileSystemProvider
{
    /// <summary>Creates a new, empty file and opens it for writing. Never replaces an existing entry.</summary>
    /// <param name="path">File to create. Its parent must exist.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>On <see cref="FileCreated"/> the caller owns the handle.</returns>
    ValueTask<CreateFileResult> CreateFileAsync(VfsPath path, CancellationToken cancellationToken);

    /// <summary>Creates one directory. Its parent must exist.</summary>
    /// <param name="path">Directory to create.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The outcome.</returns>
    ValueTask<CreateDirectoryResult> CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken);

    /// <summary>
    /// Renames or moves an entry within this provider. A directory moves with its content. Across volumes the result is
    /// <see cref="CrossDevice"/>, never a silent copy.
    /// </summary>
    /// <param name="source">Entry to move.</param>
    /// <param name="target">New path. Its parent must exist.</param>
    /// <param name="mode">Whether an existing file at <paramref name="target"/> is replaced.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The outcome.</returns>
    ValueTask<RenameResult> RenameAsync(VfsPath source, VfsPath target, RenameMode mode, CancellationToken cancellationToken);

    /// <summary>
    /// Follows every link along <paramref name="path"/> to where the entry really is. The engine needs it for the
    /// target folder: copying a folder into a link that points inside it must be refused, and only the real path shows
    /// that. A provider without links returns the path unchanged.
    /// <para>
    /// A name that leads nowhere, missing or a link to nothing, is <see cref="Listing.NotFound"/>, and must be cheap to learn:
    /// before copying a file the engine resolves the target first and asks for its full entry only when something is
    /// there (docs/adr/0023 §6). Any other answer only costs that entry.
    /// </para>
    /// </summary>
    /// <param name="path">The entry, or a name that may lead nowhere.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The outcome.</returns>
    ValueTask<ResolveResult> ResolveAsync(VfsPath path, CancellationToken cancellationToken);

    /// <summary>Deletes one entry: a file, a link (never what it points to), or an empty directory.</summary>
    /// <param name="path">Entry to delete.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The outcome.</returns>
    ValueTask<DeleteResult> DeleteAsync(VfsPath path, CancellationToken cancellationToken);

    /// <summary>
    /// Copies a file of this provider into a new file of this provider. The default streams through
    /// <see cref="IFileSystemProvider.OpenReadAsync"/> and <see cref="CreateFileAsync"/>; a provider overrides it with
    /// a faster path (a clone, a server-side copy) that keeps the same contract: never replaces, applies the source's
    /// metadata, and leaves no partial target behind on failure.
    /// </summary>
    /// <param name="source">File to copy.</param>
    /// <param name="target">New file. Its parent must exist.</param>
    /// <param name="progress">Receives bytes copied.</param>
    /// <param name="cancellationToken">Cancels the copy; the partial target is deleted.</param>
    /// <returns>The outcome.</returns>
    ValueTask<CopyFileResult> CopyFileAsync(VfsPath source, VfsPath target, ICopyProgress progress, CancellationToken cancellationToken) =>
        StreamedCopy.CopyAsync(this, source, this, target, progress, cancellationToken);
}
