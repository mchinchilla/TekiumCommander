using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.Operations;

/// <summary>The UI side of a running operation. Called from the operation's thread; implementations marshal.</summary>
internal interface IOperationObserver
{
    /// <summary>Progress, at most every <see cref="OperationContext.ProgressInterval"/> and once at the end.</summary>
    /// <param name="progress">Where the operation is.</param>
    void Progress(in OperationProgress progress);

    /// <summary>
    /// One of the sources the operation was given is done, everything under it included; one skipped or failed, wholly
    /// or in part, is never reported. Called from the pool, perhaps from several files at once.
    /// </summary>
    /// <param name="source">The source, as the request named it.</param>
    void SourceDone(VfsPath source)
    {
    }

    /// <summary>Asks the user about a conflict no standing answer covers.</summary>
    /// <param name="existing">What is at the target.</param>
    /// <param name="incoming">What would be written there.</param>
    /// <param name="cancellationToken">Cancelled with the operation.</param>
    /// <returns>The user's answer.</returns>
    ValueTask<ConflictAnswer> ConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken);
}
