using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Abstractions.FileSystem;

/// <summary>
/// A provider with a trash (the OS trash for local files). Optional: deleting on a provider without one is permanent,
/// and the UI says so before doing it (docs/adr/0013).
/// </summary>
public interface ITrashFileSystemProvider : IWritableFileSystemProvider
{
    /// <summary>Moves one entry, a folder with all its content, to the trash.</summary>
    /// <param name="path">Entry to trash.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>On <see cref="Trashed"/>, what restoring needs.</returns>
    ValueTask<TrashResult> TrashAsync(VfsPath path, CancellationToken cancellationToken);

    /// <summary>Puts a trashed entry back where it was. Never replaces what is there now.</summary>
    /// <param name="entry">From <see cref="TrashAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The outcome.</returns>
    ValueTask<RestoreResult> RestoreAsync(TrashedEntry entry, CancellationToken cancellationToken);
}
