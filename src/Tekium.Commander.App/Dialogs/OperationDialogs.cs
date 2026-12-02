using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.App.Dialogs;

/// <summary>
/// What each operation question says and which choice Enter and Esc take. Kept apart from the window so it is tested
/// without one: a permanent deletion must never be the default choice.
/// </summary>
internal sealed class OperationDialogs(RowFormat format)
{
    /// <summary>Every dialog's cancel choice (see <see cref="DialogAnswer"/>).</summary>
    public const int Cancel = 0;

    /// <summary>The go-ahead choice of a question that is not a conflict.</summary>
    public const int Accept = 1;

    public const int Overwrite = 2;

    public const int OverwriteOlder = 3;

    public const int Skip = 4;

    public const int Rename = 5;

    private Strings Strings => format.Strings;

    public DialogViewModel Target(TransferKind kind, int count, string suggestion, string? problem) =>
        new(
            kind == TransferKind.Copy ? Strings.DialogCopyTitle : Strings.DialogMoveTitle,
            kind == TransferKind.Copy ? Strings.DialogCopyPrompt(count) : Strings.DialogMovePrompt(count),
            [Go(Strings.DialogOk), Stop(Strings.DialogCancel)])
        {
            HasInput = true,
            Input = suggestion,
            Problem = problem,
        };

    public DialogViewModel FolderName() =>
        new(Strings.DialogNewFolderTitle, Strings.DialogNewFolderPrompt, [Go(Strings.DialogOk), Stop(Strings.DialogCancel)])
        {
            HasInput = true,
        };

    public DialogViewModel Delete(DeleteKind kind, int count) => kind switch
    {
        // To the trash is undoable: Enter may confirm it.
        DeleteKind.Trash => new(
            Strings.DialogDeleteTitle,
            Strings.DialogDeletePrompt(count),
            [Go(Strings.DialogDeleteConfirm), Stop(Strings.DialogCancel)]),
        DeleteKind.Permanent => Strong(Strings.DialogDeletePermanentPrompt(count)),
        DeleteKind.NoTrash => Strong(Strings.DialogNoTrashPrompt(count)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public DialogViewModel Conflict(EntrySnapshot existing, EntrySnapshot incoming)
    {
        string name = VfsPaths.TryGetParent(existing.Path, out _, out string? child) && child is not null ? child : existing.Path.Path;
        return new DialogViewModel(
            Strings.DialogConflictTitle,
            Strings.DialogConflictPrompt(name),
            [
                new DialogChoice(Overwrite, Strings.DialogConflictOverwrite) { IsDanger = true },
                new DialogChoice(OverwriteOlder, Strings.DialogConflictOverwriteOlder),
                // Keeping what is there loses nothing: Enter takes it.
                new DialogChoice(Skip, Strings.DialogConflictSkip) { IsDefault = true },
                new DialogChoice(Rename, Strings.DialogConflictRename),
                new DialogChoice(Cancel, Strings.DialogConflictCancel) { IsCancel = true },
            ])
        {
            Lines =
            [
                Strings.DialogConflictExisting(format.Size(existing.Size), format.Date(new DateTime(existing.LastWriteUtcTicks, DateTimeKind.Utc))),
                Strings.DialogConflictIncoming(format.Size(incoming.Size), format.Date(new DateTime(incoming.LastWriteUtcTicks, DateTimeKind.Utc))),
            ],
            ForAllLabel = Strings.DialogConflictForAll,
        };
    }

    /// <summary>The choice of a conflict dialog as the engine's answer.</summary>
    public static ConflictAnswer ToConflict(DialogAnswer answer) => answer.Choice switch
    {
        Overwrite => new ConflictAnswer(ConflictAction.Overwrite, answer.ForAll),
        OverwriteOlder => new ConflictAnswer(ConflictAction.OverwriteOlder, answer.ForAll),
        Skip => new ConflictAnswer(ConflictAction.Skip, answer.ForAll),
        Rename => new ConflictAnswer(ConflictAction.Rename, answer.ForAll),
        // Cancel, or the window closed any other way.
        _ => new ConflictAnswer(ConflictAction.Cancel, ForAll: true),
    };

    public DialogViewModel Report(IReadOnlyList<string> lines) =>
        new(Strings.ReportTitle, null, [new DialogChoice(Accept, Strings.DialogOk) { IsDefault = true, IsCancel = true }])
        {
            Lines = lines,
        };

    public DialogViewModel QuitWhileBusy() =>
        new(
            Strings.DialogQuitBusyTitle,
            Strings.DialogQuitBusyPrompt,
            [new DialogChoice(Accept, Strings.DialogQuitBusyConfirm) { IsDanger = true }, new DialogChoice(Cancel, Strings.DialogCancel) { IsDefault = true, IsCancel = true }]);

    private static DialogChoice Go(string label) => new(Accept, label) { IsDefault = true };

    private static DialogChoice Stop(string label) => new(Cancel, label) { IsCancel = true };

    /// <summary>Permanent deletion: Enter and Esc both cancel; only a deliberate click deletes.</summary>
    private DialogViewModel Strong(string prompt) =>
        new(
            Strings.DialogDeletePermanentTitle,
            prompt,
            [new DialogChoice(Accept, Strings.DialogDeletePermanentConfirm) { IsDanger = true }, new DialogChoice(Cancel, Strings.DialogCancel) { IsDefault = true, IsCancel = true }]);
}
