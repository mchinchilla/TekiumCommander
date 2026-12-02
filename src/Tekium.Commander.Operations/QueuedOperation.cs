namespace Tekium.Commander.Operations;

/// <summary>An operation in the queue: waiting, running or finished. Cancel works in every state.</summary>
internal sealed class QueuedOperation : IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Lock _gate = new();
    private bool _finished;

    public QueuedOperation(OperationRequest request) => Request = request;

    public OperationRequest Request { get; }

    /// <summary>Completes with the report; never faults for an expected I/O result.</summary>
    public Task<OperationReport> Completion { get; internal set; } = null!;

    internal CancellationToken Token => _cancellation.Token;

    /// <summary>Stops it: a waiting one never starts, a running one stops after cleaning up the entry in hand.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            if (!_finished)
            {
                _cancellation.Cancel();
            }
        }
    }

    /// <summary>Releases the cancellation source; the queue calls it when the operation ends.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (!_finished)
            {
                _finished = true;
                _cancellation.Dispose();
            }
        }
    }
}
