using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.FileSystem.Files;

/// <summary>One OS's trash for the local provider (docs/adr/0013). Blocking underneath, like <see cref="ILocalFiles"/>.</summary>
internal interface ILocalTrash
{
    ValueTask<TrashResult> TrashAsync(VfsPath path, CancellationToken cancellationToken);

    ValueTask<RestoreResult> RestoreAsync(TrashedEntry entry, CancellationToken cancellationToken);
}
