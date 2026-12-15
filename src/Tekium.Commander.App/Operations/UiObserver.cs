using System.Collections.Concurrent;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.Operations;

namespace Tekium.Commander.App.Operations;

/// <summary>
/// One operation's view of the UI. The engine calls it from the pool: progress is posted to the UI thread and dropped
/// once the operation has ended there; conflicts are asked on the UI thread, or answered Cancel while closing. Each
/// source done goes to <paramref name="sourceDone"/>, if given, on the UI thread: the panel unmarks it as it goes.
/// </summary>
internal sealed class UiObserver(OperationsViewModel owner, string title, Action<VfsPath>? sourceDone = null) : IOperationObserver
{
    /// <summary>Set on the UI thread when the operation's completion has been handled: later posts are stale.</summary>
    public bool Ended { get; set; }

    public string Title => title;

    /// <summary>This operation's own rate: the next one in the queue starts from nothing.</summary>
    public TransferRate Rate { get; } = new();

    /// <summary>Speed and time left as last shown, and when (operation time): they change once a second, not per report.</summary>
    public string? RateText { get; set; }

    public TimeSpan RateShownAt { get; set; }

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

    /// <summary>Sources done and not yet handed to the UI: <see cref="Drain"/> takes them, posted or at the end.</summary>
    private readonly ConcurrentQueue<VfsPath> _done = new();

    public void SourceDone(VfsPath source)
    {
        if (sourceDone is not null)
        {
            _done.Enqueue(source);
            Dispatcher.UIThread.Post(Drain);
        }
    }

    /// <summary>
    /// On the UI thread: hands over the sources done so far. Called once more as the operation ends there, before
    /// <see cref="Ended"/>, so the last ones are not lost behind the completion.
    /// </summary>
    public void Drain()
    {
        if (Ended || sourceDone is not { } done)
        {
            return;
        }

        while (_done.TryDequeue(out VfsPath source))
        {
            done(source);
        }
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
