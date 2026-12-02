using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.App.Operations;

/// <summary>
/// Every question an operation asks the user. The window implements it with dialogs; tests script it. Called on the
/// UI thread.
/// </summary>
internal interface IOperationPrompts
{
    /// <summary>The target folder for a copy or move.</summary>
    /// <param name="kind">Copy or move.</param>
    /// <param name="count">How many entries.</param>
    /// <param name="suggestion">Pre-filled: the other panel's folder.</param>
    /// <param name="problem">Why the previous answer was refused, in the current language; null the first time.</param>
    /// <returns>The typed path, or null when cancelled.</returns>
    Task<string?> AskTargetAsync(TransferKind kind, int count, string suggestion, string? problem);

    /// <returns>The name, or null when cancelled.</returns>
    Task<string?> AskFolderNameAsync();

    /// <returns>True to go ahead.</returns>
    Task<bool> ConfirmDeleteAsync(DeleteKind kind, int count);

    /// <param name="existing">What is at the target.</param>
    /// <param name="incoming">What would be written there.</param>
    /// <param name="cancellationToken">Cancelled with the operation: the question must close, its answer is no longer read.</param>
    Task<ConflictAnswer> AskConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken);

    /// <summary>What went wrong, one line each, already in the current language.</summary>
    Task ShowReportAsync(IReadOnlyList<string> lines);

    /// <returns>True to cancel what is running and quit.</returns>
    Task<bool> ConfirmQuitWhileBusyAsync();
}
