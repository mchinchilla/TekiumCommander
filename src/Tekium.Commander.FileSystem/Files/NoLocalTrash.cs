using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>
/// Windows, for now: the Recycle Bin needs IFileOperation with a progress sink to learn where an item lands, and
/// restoring needs its $I/$R layout. Too much to write without running it (docs/adr/0013), so every entry reports
/// <see cref="NoTrash"/> and the UI offers permanent deletion instead.
/// </summary>
internal sealed class NoLocalTrash : ILocalTrash
{
    public ValueTask<TrashResult> TrashAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<TrashResult>(new NoTrash(path));

    public ValueTask<RestoreResult> RestoreAsync(TrashedEntry entry, CancellationToken cancellationToken) =>
        ValueTask.FromResult<RestoreResult>(new NotFound(entry.Original));
}
