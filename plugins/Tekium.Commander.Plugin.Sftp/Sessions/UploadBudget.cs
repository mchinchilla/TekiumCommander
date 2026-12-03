namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// Bytes the uploads of one connection may have sent and not yet acknowledged, together (docs/adr/0024 §6). Shared,
/// so several uploads at once keep one connection's backlog where one upload's was: the time a slow link takes to drain
/// it, and so the point where a slow link is taken for a stalled one, does not change with how many upload at once.
/// </summary>
internal sealed class UploadBudget(long capacity)
{
    private readonly Lock _lock = new();
    private long _free = capacity;
    private readonly long _capacity = capacity;
    private long _peak;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Someone read <see cref="Changed"/> since the last return: only then is a return worth a signal.</summary>
    private bool _watched;

    public long Capacity => _capacity;

    /// <summary>The most ever out at once, for tests.</summary>
    public long Peak
    {
        get
        {
            lock (_lock)
            {
                return _peak;
            }
        }
    }

    /// <summary>Completes on the next return. Read it before <see cref="TryTake"/>, so a return in between is not missed.</summary>
    public Task Changed
    {
        get
        {
            lock (_lock)
            {
                _watched = true;
                return _changed.Task;
            }
        }
    }

    public bool TryTake(long bytes)
    {
        lock (_lock)
        {
            if (bytes > _free)
            {
                return false;
            }

            Out(bytes);
            return true;
        }
    }

    /// <summary>Takes without waiting: a write SSH.NET will refuse before sending it, after a barrier showed one failed.</summary>
    public void Take(long bytes)
    {
        lock (_lock)
        {
            Out(bytes);
        }
    }

    public void Return(long bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        TaskCompletionSource? changed = null;
        lock (_lock)
        {
            _free += bytes;
            if (_watched)
            {
                // One return per acknowledged write: a new signal only when someone waits for one.
                _watched = false;
                changed = _changed;
                _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        changed?.TrySetResult();
    }

    private void Out(long bytes)
    {
        _free -= bytes;
        _peak = Math.Max(_peak, _capacity - _free);
    }
}
