using Tekium.Commander.Core.Modules;

namespace Tekium.Commander.Operations;

/// <summary>
/// Runs operations one at a time, in order, off the caller's thread (PLAN.md D6), and keeps the journals of finished
/// ones for undo, newest last. An undo is not itself undoable.
/// </summary>
internal sealed class OperationQueue(ModuleCatalog catalog, TimeProvider time) : IDisposable
{
    /// <summary>How many finished operations undo can reach back.</summary>
    public const int HistoryLimit = 32;

    private readonly Lock _gate = new();
    private readonly List<UndoJournal> _history = [];
    private readonly List<QueuedOperation> _pending = [];
    private Task _tail = Task.CompletedTask;

    public bool CanUndo
    {
        get
        {
            lock (_gate)
            {
                return _history.Count > 0;
            }
        }
    }

    /// <summary>Some operation is running or waiting.</summary>
    public bool IsBusy
    {
        get
        {
            lock (_gate)
            {
                return _pending.Count > 0;
            }
        }
    }

    /// <summary>Completes when every operation queued so far has ended.</summary>
    public Task WhenIdle
    {
        get
        {
            lock (_gate)
            {
                return _tail;
            }
        }
    }

    /// <summary>
    /// Cancels the running operation and every waiting one: closing the window must not leave work running, nor
    /// start work the user can no longer see (docs/adr/0014).
    /// </summary>
    public void CancelAll()
    {
        QueuedOperation[] pending;
        lock (_gate)
        {
            pending = [.. _pending];
        }

        foreach (QueuedOperation operation in pending)
        {
            operation.Cancel();
        }
    }

    public QueuedOperation Enqueue(OperationRequest request, IOperationObserver observer)
    {
        var operation = new QueuedOperation(request);
        lock (_gate)
        {
            _pending.Add(operation);
            // Each operation starts when the previous one ends, in the order they were queued: a copy queued before a
            // delete of its source must finish first. (A semaphore does not promise that order.)
            Task<OperationReport> run = RunAfterAsync(_tail, operation, observer);
            operation.Completion = run;
            _tail = run;
        }

        return operation;
    }

    /// <summary>Queues the undo of the newest finished operation with anything to undo, or returns null.</summary>
    public QueuedOperation? UndoLast(IOperationObserver observer)
    {
        UndoJournal journal;
        lock (_gate)
        {
            if (_history.Count == 0)
            {
                return null;
            }

            journal = _history[^1];
            _history.RemoveAt(_history.Count - 1);
        }

        return Enqueue(new UndoRequest(journal), observer);
    }

    /// <summary>Waits for every queued operation to end. Disposing does not cancel them.</summary>
    public void Dispose()
    {
        Task tail;
        lock (_gate)
        {
            tail = _tail;
        }

        tail.Wait();
    }

    private async Task<OperationReport> RunAfterAsync(Task previous, QueuedOperation operation, IOperationObserver observer)
    {
        // The previous run never faults for expected I/O; a bug there must not stop the queue.
        await previous.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default)
            .ConfigureAwait(false);
        try
        {
            OperationReport report = await Task.Run(
                () => OperationRunner.RunAsync(operation.Request, catalog, observer, time, operation.Token),
                CancellationToken.None).ConfigureAwait(false);
            if (operation.Request.Value is not UndoRequest && !report.Journal.IsEmpty)
            {
                lock (_gate)
                {
                    _history.Add(report.Journal);
                    if (_history.Count > HistoryLimit)
                    {
                        _history.RemoveAt(0);
                    }
                }
            }

            return report;
        }
        finally
        {
            lock (_gate)
            {
                _pending.Remove(operation);
            }

            operation.Dispose();
        }
    }
}
