using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Plugin.Archives.Blocking;

/// <summary>
/// A thread of its own for a library that reads synchronously (docs/adr/0043 §2). Its reads block this thread, never
/// one of the pool's: an archive on a stalled server must not starve the rest of the app. Runs one piece of work at a
/// time, in order. The thread ends when this is disposed, so an unloaded plugin leaves nothing running.
/// </summary>
internal sealed class BlockingWorker : IAsyncDisposable
{
    private readonly BlockingCollection<Action> _work = [];
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;

    public BlockingWorker()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "archive library" };
        thread.Start();
    }

    /// <summary>Runs <paramref name="work"/> on this worker's thread; what it throws comes out of the task.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Hands whatever the work threw to the task awaiting it: an exception escaping a thread of its own would end the process.")]
    public Task<T> RunAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });
        return done.Task;
    }

    /// <summary>Lets the work already given finish, then ends the thread.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _work.CompleteAdding();
        await _ended.Task.ConfigureAwait(false);
        _work.Dispose();
    }

    private void Run()
    {
        foreach (Action work in _work.GetConsumingEnumerable())
        {
            work();
        }

        _ended.SetResult();
    }
}
