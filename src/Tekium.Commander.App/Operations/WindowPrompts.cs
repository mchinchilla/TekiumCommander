using Avalonia.Controls;
using Avalonia.Threading;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.App.Dialogs;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.App.Operations;

/// <summary>
/// The operation questions and the modules' questions as modal dialogs over the main window, in its reading direction,
/// one at a time across both (docs/adr/0014, 0022).
/// </summary>
internal sealed class WindowPrompts(Window owner, RowFormat format) : IOperationPrompts, IUserPrompts
{
    private readonly OperationDialogs _dialogs = new(format);
    private Task _shown = Task.CompletedTask;

    public async Task<string?> AskTargetAsync(TransferKind kind, int count, string suggestion, string? problem)
    {
        DialogAnswer answer = await ShowAsync(_dialogs.Target(kind, count, suggestion, problem));
        return answer.Choice == OperationDialogs.Accept ? answer.Input : null;
    }

    public async Task<string?> AskPackAsync(int count, string suggestion, IReadOnlyList<PackFormat> formats, int format, string? problem)
    {
        DialogAnswer answer = await ShowAsync(_dialogs.Pack(count, suggestion, formats, format, problem));
        return answer.Choice == OperationDialogs.Accept ? answer.Input : null;
    }

    public async Task<UnpackChoice?> AskUnpackAsync(int count, string suggestion, bool folderPerArchive, string? problem)
    {
        DialogAnswer answer = await ShowAsync(_dialogs.Unpack(count, suggestion, folderPerArchive, problem));
        return answer.Choice == OperationDialogs.Accept ? new UnpackChoice(answer.Input ?? string.Empty, answer.ForAll) : null;
    }

    public async Task<string?> AskFolderNameAsync()
    {
        DialogAnswer answer = await ShowAsync(_dialogs.FolderName());
        return answer.Choice == OperationDialogs.Accept ? answer.Input : null;
    }

    public async Task<string?> AskNewNameAsync(string current, int selected, string? problem)
    {
        DialogAnswer answer = await ShowAsync(_dialogs.NewName(current, selected, problem));
        return answer.Choice == OperationDialogs.Accept ? answer.Input : null;
    }

    public async Task<string?> AskFavoriteNameAsync(string current)
    {
        DialogAnswer answer = await ShowAsync(_dialogs.FavoriteName(current));
        return answer.Choice == OperationDialogs.Accept ? answer.Input : null;
    }

    public async Task<MarkChoice?> AskMarkPatternAsync(bool mark, string suggestion, bool folders)
    {
        DialogAnswer answer = await ShowAsync(_dialogs.MarkPattern(mark, suggestion, folders));
        return answer.Choice == OperationDialogs.Accept ? new MarkChoice(answer.Input ?? string.Empty, answer.ForAll) : null;
    }

    public async Task<bool> ConfirmDeleteAsync(DeleteKind kind, int count) =>
        (await ShowAsync(_dialogs.Delete(kind, count))).Choice == OperationDialogs.Accept;

    public async Task<ConflictAnswer> AskConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken) =>
        OperationDialogs.ToConflict(await ShowAsync(_dialogs.Conflict(existing, incoming), cancellationToken));

    public Task ShowReportAsync(IReadOnlyList<string> lines) => ShowAsync(_dialogs.Report(lines));

    public Task ShowTestResultAsync(IReadOnlyList<string> lines) => ShowAsync(_dialogs.TestResult(lines));

    public Task ShowCompareResultAsync(IReadOnlyList<string> lines) => ShowAsync(_dialogs.CompareResult(lines));

    /// <summary>Why F3 cannot show a file (docs/adr/0035).</summary>
    public Task ShowViewProblemAsync(string message) => ShowAsync(_dialogs.ViewProblem(message));

    public async Task<bool> ConfirmQuitWhileBusyAsync() =>
        (await ShowAsync(_dialogs.QuitWhileBusy())).Choice == OperationDialogs.Accept;

    /// <summary>Asked by a module from any thread; shown on the UI thread.</summary>
    public async ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken)
    {
        DialogAnswer answer = await Dispatcher.UIThread.InvokeAsync(() => ShowAsync(_dialogs.HostKey(question), cancellationToken));
        return cancellationToken.IsCancellationRequested ? new Cancelled() : OperationDialogs.ToHostKey(answer);
    }

    /// <summary>Asked by a module from any thread; shown on the UI thread.</summary>
    public async ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken)
    {
        DialogAnswer answer = await Dispatcher.UIThread.InvokeAsync(() => ShowAsync(_dialogs.Secret(question), cancellationToken));
        return cancellationToken.IsCancellationRequested ? new Cancelled() : OperationDialogs.ToSecret(answer);
    }

    private int _open;

    /// <summary>
    /// Whether a question is open (true) or the last one closed (false). The panels follow nothing meanwhile
    /// (docs/adr/0054): an operation reads its panel's folder after the answer, and it must still be the one asked about.
    /// </summary>
    public Action<bool>? Asking { get; set; }

    /// <summary>
    /// One question at a time: a conflict arriving while the user types a target waits, so their Enter never answers a
    /// question they have not read. UI thread only.
    /// </summary>
    private async Task<DialogAnswer> ShowAsync(DialogViewModel viewModel, CancellationToken cancellationToken = default)
    {
        Task previous = _shown;
        var done = new TaskCompletionSource();
        _shown = done.Task;
        _open++;
        Asking?.Invoke(true);
        try
        {
            await previous;
            if (cancellationToken.IsCancellationRequested)
            {
                return default;
            }

            var dialog = new DialogWindow(viewModel, cancellationToken) { FlowDirection = owner.FlowDirection };
            WindowLook.CopyShape(owner, dialog);
            return await dialog.ShowDialog<DialogAnswer>(owner);
        }
        finally
        {
            _open--;
            Asking?.Invoke(_open > 0);
            done.SetResult();
        }
    }
}
