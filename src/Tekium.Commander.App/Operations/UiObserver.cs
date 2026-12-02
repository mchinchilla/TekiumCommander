using Avalonia.Threading;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.Operations;

namespace Tekium.Commander.App.Operations;

/// <summary>
/// One operation's view of the UI. The engine calls it from the pool: progress is posted to the UI thread and dropped
/// once the operation has ended there; conflicts are asked on the UI thread, or answered Cancel while closing.
/// </summary>
internal sealed class UiObserver(OperationsViewModel owner, string title) : IOperationObserver
{
    /// <summary>Set on the UI thread when the operation's completion has been handled: later posts are stale.</summary>
    public bool Ended { get; set; }

    public string Title => title;

    public void Progress(in OperationProgress progress)
    {
        OperationProgress copy = progress;
        Dispatcher.UIThread.Post(() =>
        {
            if (!Ended)
            {
                owner.Show(this, copy);
            }
        });
    }

    public async ValueTask<ConflictAnswer> ConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken)
    {
        var cancelAll = new ConflictAnswer(ConflictAction.Cancel, ForAll: true);
        if (owner.IsClosing || cancellationToken.IsCancellationRequested)
        {
            return cancelAll;
        }

        // A question left open must not hold a cancelled operation, or a closing window, forever: cancelling answers it.
        var cancelled = new TaskCompletionSource<ConflictAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration = cancellationToken.Register(() => cancelled.TrySetResult(cancelAll));
        Task<ConflictAnswer> asked = Dispatcher.UIThread.InvokeAsync(() => owner.AskConflictAsync(existing, incoming, cancellationToken));
        return await await Task.WhenAny(asked, cancelled.Task);
    }
}
