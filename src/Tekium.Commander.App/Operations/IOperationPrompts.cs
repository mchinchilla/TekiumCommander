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

    /// <summary>The archive to pack into (docs/adr/0042): its path, whose suffix the format list rewrites.</summary>
    /// <param name="count">How many entries.</param>
    /// <param name="suggestion">Pre-filled: in the other panel's folder, named after what is packed.</param>
    /// <param name="formats">The formats that can be packed, in the list's order.</param>
    /// <param name="format">The one the suggestion ends in.</param>
    /// <param name="problem">Why the previous answer was refused, in the current language; null the first time.</param>
    /// <returns>The typed path, or null when cancelled.</returns>
    Task<string?> AskPackAsync(int count, string suggestion, IReadOnlyList<PackFormat> formats, int format, string? problem);

    /// <summary>The folder to unpack archives into (docs/adr/0042 §2).</summary>
    /// <param name="count">How many archives.</param>
    /// <param name="suggestion">Pre-filled: the other panel's folder.</param>
    /// <param name="folderPerArchive">The check box as it starts.</param>
    /// <param name="problem">Why the previous answer was refused; null the first time.</param>
    /// <returns>The choice, or null when cancelled.</returns>
    Task<UnpackChoice?> AskUnpackAsync(int count, string suggestion, bool folderPerArchive, string? problem);

    /// <returns>The name, or null when cancelled.</returns>
    Task<string?> AskFolderNameAsync();

    /// <summary>Shift+F6 (docs/adr/0053): the new name of one entry.</summary>
    /// <param name="current">Pre-filled: the name as it is.</param>
    /// <param name="selected">How much of it starts selected, from the start: a file's name without its extension.</param>
    /// <param name="problem">Why the previous answer was refused; null the first time.</param>
    /// <returns>The name exactly as typed, or null when cancelled.</returns>
    Task<string?> AskNewNameAsync(string current, int selected, string? problem);

    /// <summary>The names to mark (+) or unmark (−) in the active panel (docs/adr/0050).</summary>
    /// <param name="mark">True for +, false for −.</param>
    /// <param name="suggestion">Pre-filled and selected: the last pattern, or <c>*</c>.</param>
    /// <param name="folders">The check box as it starts.</param>
    /// <returns>The choice, or null when cancelled.</returns>
    Task<MarkChoice?> AskMarkPatternAsync(bool mark, string suggestion, bool folders);

    /// <summary>A favorite's new name (docs/adr/0056), starting from its current one, all selected.</summary>
    /// <param name="current">The name it has.</param>
    /// <returns>The name typed, or null when cancelled.</returns>
    Task<string?> AskFavoriteNameAsync(string current);

    /// <returns>True to go ahead.</returns>
    Task<bool> ConfirmDeleteAsync(DeleteKind kind, int count);

    /// <param name="existing">What is at the target.</param>
    /// <param name="incoming">What would be written there.</param>
    /// <param name="cancellationToken">Cancelled with the operation: the question must close, its answer is no longer read.</param>
    Task<ConflictAnswer> AskConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken);

    /// <summary>What testing archives found (docs/adr/0042 §5), whether or not anything failed.</summary>
    Task ShowTestResultAsync(IReadOnlyList<string> lines);

    /// <summary>What comparing two files by content found (docs/adr/0062): the two files, then the answer.</summary>
    Task ShowCompareResultAsync(IReadOnlyList<string> lines);

    /// <summary>What went wrong, one line each, already in the current language.</summary>
    Task ShowReportAsync(IReadOnlyList<string> lines);

    /// <returns>True to cancel what is running and quit.</returns>
    Task<bool> ConfirmQuitWhileBusyAsync();
}
