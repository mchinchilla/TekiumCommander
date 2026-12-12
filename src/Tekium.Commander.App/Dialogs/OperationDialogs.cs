using System.Globalization;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Prompts;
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

    /// <summary>Trust a server key for this session only.</summary>
    public const int TrustOnce = 6;

    /// <summary>Trust a server key and remember it.</summary>
    public const int TrustAlways = 7;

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

    /// <summary>
    /// Alt+F5 (docs/adr/0042): the archive's path, and a list of formats. Picking a format swaps the suffix the typed
    /// name ends in, so the name always says the format; a name typed with another known suffix packs into that one.
    /// </summary>
    public DialogViewModel Pack(int count, string suggestion, IReadOnlyList<PackFormat> formats, int format, string? problem)
    {
        string[] names = new string[formats.Count];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = formats[i].Name;
        }

        var dialog = new DialogViewModel(Strings.DialogPackTitle, Strings.DialogPackPrompt(count), [Go(Strings.DialogOk), Stop(Strings.DialogCancel)])
        {
            HasInput = true,
            Input = suggestion,
            Problem = problem,
            Options = names,
            OptionsLabel = Strings.DialogPackFormat,
            SelectedOption = format,
        };
        int shown = format;
        dialog.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(DialogViewModel.SelectedOption) || dialog.SelectedOption < 0 || dialog.SelectedOption >= formats.Count)
            {
                return;
            }

            string before = formats[shown].Suffix;
            shown = dialog.SelectedOption;
            string typed = dialog.Input;
            dialog.Input = typed.EndsWith(before, StringComparison.OrdinalIgnoreCase)
                ? string.Concat(typed.AsSpan(0, typed.Length - before.Length), formats[shown].Suffix)
                : typed + formats[shown].Suffix;
        };
        return dialog;
    }

    /// <summary>Alt+F9 (docs/adr/0042 §2): the target folder, and whether each archive gets a folder of its own.</summary>
    public DialogViewModel Unpack(int count, string suggestion, bool folderPerArchive, string? problem) =>
        new(Strings.DialogUnpackTitle, Strings.DialogUnpackPrompt(count), [Go(Strings.DialogOk), Stop(Strings.DialogCancel)])
        {
            HasInput = true,
            Input = suggestion,
            Problem = problem,
            ForAllLabel = Strings.DialogUnpackFolderPerArchive,
            ForAll = folderPerArchive,
        };

    public DialogViewModel FolderName() =>
        new(Strings.DialogNewFolderTitle, Strings.DialogNewFolderPrompt, [Go(Strings.DialogOk), Stop(Strings.DialogCancel)])
        {
            HasInput = true,
        };

    /// <summary>A favorite's name (docs/adr/0056): never empty, so OK waits for something typed.</summary>
    public DialogViewModel FavoriteName(string current) =>
        new(Strings.DialogFavoriteTitle, Strings.DialogFavoritePrompt, [new DialogChoice(Accept, Strings.DialogOk) { IsDefault = true, NeedsInput = true }, Stop(Strings.DialogCancel)])
        {
            HasInput = true,
            Input = current,
        };

    /// <summary>Shift+F6 (docs/adr/0053): the current name, with only <paramref name="selected"/> characters selected.</summary>
    public DialogViewModel NewName(string current, int selected, string? problem) =>
        new(Strings.DialogRenameTitle, Strings.DialogRenamePrompt(current), [Go(Strings.DialogOk), Stop(Strings.DialogCancel)])
        {
            HasInput = true,
            Input = current,
            InputSelected = selected,
            Problem = problem,
        };

    /// <summary>+ and − (docs/adr/0050): the pattern, how to write one, and whether folders count.</summary>
    public DialogViewModel MarkPattern(bool mark, string suggestion, bool folders) =>
        new(
            mark ? Strings.DialogMarkTitle : Strings.DialogUnmarkTitle,
            mark ? Strings.DialogMarkPrompt : Strings.DialogUnmarkPrompt,
            [Go(Strings.DialogOk), Stop(Strings.DialogCancel)])
        {
            Lines = [Strings.DialogMarkHint],
            HasInput = true,
            Input = suggestion,
            ForAllLabel = Strings.DialogMarkFolders,
            ForAll = folders,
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

    /// <summary>Alt+Shift+F9's result: what failed, or that nothing did.</summary>
    public DialogViewModel TestResult(IReadOnlyList<string> lines) =>
        new(Strings.DialogTestTitle, null, [new DialogChoice(Accept, Strings.DialogOk) { IsDefault = true, IsCancel = true }])
        {
            Lines = lines,
        };

    /// <summary>Compare by content's answer (docs/adr/0062): which two files, then whether they differ and where.</summary>
    public DialogViewModel CompareResult(IReadOnlyList<string> lines) =>
        new(Strings.DialogCompareTitle, null, [new DialogChoice(Accept, Strings.DialogOk) { IsDefault = true, IsCancel = true }])
        {
            Lines = lines,
        };

    /// <summary>F3 on a file that cannot be viewed (docs/adr/0035): why, and OK.</summary>
    public DialogViewModel ViewProblem(string message) =>
        new(Strings.ViewerProblemTitle, message, [new DialogChoice(Accept, Strings.DialogOk) { IsDefault = true, IsCancel = true }]);

    public DialogViewModel QuitWhileBusy() =>
        new(
            Strings.DialogQuitBusyTitle,
            Strings.DialogQuitBusyPrompt,
            [new DialogChoice(Accept, Strings.DialogQuitBusyConfirm) { IsDanger = true }, new DialogChoice(Cancel, Strings.DialogCancel) { IsDefault = true, IsCancel = true }]);

    /// <summary>
    /// A server key nobody trusted yet. Not connecting is the default: Enter and Esc both decline, so trusting a key is
    /// always a deliberate choice (docs/adr/0021).
    /// </summary>
    public DialogViewModel HostKey(HostKeyQuestion question) =>
        new(
            Strings.DialogHostKeyTitle,
            Strings.DialogHostKeyPrompt(question.Authority.ToString(), question.Algorithm),
            [
                new DialogChoice(TrustAlways, Strings.DialogHostKeyTrustAlways) { IsDanger = true },
                new DialogChoice(TrustOnce, Strings.DialogHostKeyTrustOnce) { IsDanger = true },
                new DialogChoice(Cancel, Strings.DialogHostKeyDecline) { IsDefault = true, IsCancel = true },
            ])
        {
            Lines = [question.Fingerprint, Strings.DialogHostKeyAdvice],
        };

    /// <summary>The dialog's answer to a host key question; anything but a trust choice declines.</summary>
    public static HostKeyAnswer ToHostKey(DialogAnswer answer) => answer.Choice switch
    {
        TrustAlways => new HostKeyTrusted(Remember: true),
        TrustOnce => new HostKeyTrusted(Remember: false),
        _ => new Declined(),
    };

    /// <summary>A password, a key's passphrase, or the server's own question: typed masked, never pre-filled.</summary>
    public DialogViewModel Secret(SecretQuestion question)
    {
        string? problem = question.Retry ? Strings.DialogSecretRejected : null;
        return question.Kind switch
        {
            // Never empty: SSH has no empty password, and a key that asks has a passphrase.
            SecretKind.Password => Masked(Strings.DialogPasswordPrompt(question.Authority.ToString()), [], problem, required: true),
            SecretKind.KeyPassphrase => Masked(Strings.DialogPassphrasePrompt(question.Detail ?? string.Empty), [], problem, required: true),
            // The server's words are untrusted: shown apart, as the server's, without control or direction characters.
            SecretKind.ServerPrompt => Masked(Strings.DialogServerPromptPrompt(question.Authority.ToString()), [Printable(question.Detail)], problem, required: false),
            _ => throw new ArgumentOutOfRangeException(nameof(question), question.Kind, null),
        };
    }

    /// <summary>The dialog's answer to a secret question; cancel declines.</summary>
    public static SecretAnswer ToSecret(DialogAnswer answer) =>
        answer.Choice == Accept ? new SecretGiven(answer.Input ?? string.Empty) : new Declined();

    /// <param name="prompt">What is asked.</param>
    /// <param name="lines">Lines under it.</param>
    /// <param name="problem">Why the last answer was refused; null when none was.</param>
    /// <param name="required">OK only with something typed. A server's own question may take an empty answer.</param>
    private DialogViewModel Masked(string prompt, IReadOnlyList<string> lines, string? problem, bool required) =>
        new(Strings.DialogSignInTitle, prompt, [new DialogChoice(Accept, Strings.DialogOk) { IsDefault = true, NeedsInput = required }, Stop(Strings.DialogCancel)])
        {
            HasInput = true,
            IsSecret = true,
            Lines = lines,
            Problem = problem,
        };

    /// <summary>
    /// Text from a server, made safe to show: control characters (a terminal escape, a line feed faking another line)
    /// and format characters (a direction override reordering what is read) become spaces.
    /// </summary>
    private static string Printable(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return string.Create(text.Length, text, static (span, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                char c = source[i];
                span[i] = char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format ? ' ' : c;
            }
        });
    }

    private static DialogChoice Go(string label) => new(Accept, label) { IsDefault = true };

    private static DialogChoice Stop(string label) => new(Cancel, label) { IsCancel = true };

    /// <summary>Permanent deletion: Enter and Esc both cancel; only a deliberate click deletes.</summary>
    private DialogViewModel Strong(string prompt) =>
        new(
            Strings.DialogDeletePermanentTitle,
            prompt,
            [new DialogChoice(Accept, Strings.DialogDeletePermanentConfirm) { IsDanger = true }, new DialogChoice(Cancel, Strings.DialogCancel) { IsDefault = true, IsCancel = true }]);
}
