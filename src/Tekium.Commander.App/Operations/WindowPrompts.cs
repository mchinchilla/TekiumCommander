using Avalonia.Controls;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.App.Dialogs;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.App.Operations;

/// <summary>The operation questions as modal dialogs over the main window, in its reading direction.</summary>
internal sealed class WindowPrompts(Window owner, RowFormat format) : IOperationPrompts
{
    private readonly OperationDialogs _dialogs = new(format);
    private Task _shown = Task.CompletedTask;

    public async Task<string?> AskTargetAsync(TransferKind kind, int count, string suggestion, string? problem)
    {
        DialogAnswer answer = await ShowAsync(_dialogs.Target(kind, count, suggestion, problem));
        return answer.Choice == OperationDialogs.Accept ? answer.Input : null;
    }

    public async Task<string?> AskFolderNameAsync()
    {
        DialogAnswer answer = await ShowAsync(_dialogs.FolderName());
        return answer.Choice == OperationDialogs.Accept ? answer.Input : null;
    }

    public async Task<bool> ConfirmDeleteAsync(DeleteKind kind, int count) =>
        (await ShowAsync(_dialogs.Delete(kind, count))).Choice == OperationDialogs.Accept;

    public async Task<ConflictAnswer> AskConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken) =>
        OperationDialogs.ToConflict(await ShowAsync(_dialogs.Conflict(existing, incoming), cancellationToken));

    public Task ShowReportAsync(IReadOnlyList<string> lines) => ShowAsync(_dialogs.Report(lines));

    public async Task<bool> ConfirmQuitWhileBusyAsync() =>
        (await ShowAsync(_dialogs.QuitWhileBusy())).Choice == OperationDialogs.Accept;

    /// <summary>
    /// One question at a time: a conflict arriving while the user types a target waits, so their Enter never answers a
    /// question they have not read. UI thread only.
    /// </summary>
    private async Task<DialogAnswer> ShowAsync(DialogViewModel viewModel, CancellationToken cancellationToken = default)
    {
        Task previous = _shown;
        var done = new TaskCompletionSource();
        _shown = done.Task;
        try
        {
            await previous;
            if (cancellationToken.IsCancellationRequested)
            {
                return default;
            }

            var dialog = new DialogWindow(viewModel, cancellationToken) { FlowDirection = owner.FlowDirection };
            return await dialog.ShowDialog<DialogAnswer>(owner);
        }
        finally
        {
            done.SetResult();
        }
    }
}
