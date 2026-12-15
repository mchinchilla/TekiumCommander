using System.Diagnostics;
using System.Globalization;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// Watches the thread pool while something runs: how late a timer's continuation gets to run (a pool short of threads
/// runs it seconds late) and the most threads and queued work items seen. For a connect that times out on a loaded
/// runner: the server log says the client never sent its greeting, and this says whether the client's own pool was
/// starved meanwhile.
/// </summary>
internal sealed class PoolProbe : IAsyncDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(50);

    private readonly CancellationTokenSource _stop = new();
    private readonly Task _watching;
    private readonly int _startThreads = ThreadPool.ThreadCount;
    private readonly long _startPending = ThreadPool.PendingWorkItemCount;
    private TimeSpan _worstLag;
    private int _mostThreads;
    private long _mostPending;
    private int _samples;

    public PoolProbe() => _watching = WatchAsync();

    /// <summary>What was seen so far, in one line for a failure message.</summary>
    public string Report()
    {
        ThreadPool.GetMinThreads(out int minWorkers, out _);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"pool: {Environment.ProcessorCount} CPUs, min {minWorkers} workers; threads {_startThreads} at start, {Volatile.Read(ref _mostThreads)} at most, " +
            $"{ThreadPool.ThreadCount} now; queued {_startPending} at start, {Interlocked.Read(ref _mostPending)} at most, {ThreadPool.PendingWorkItemCount} now; " +
            $"a 50 ms timer ran up to {_worstLag.TotalMilliseconds:F0} ms late ({Volatile.Read(ref _samples)} samples)");
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _watching.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    private async Task WatchAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            long before = Stopwatch.GetTimestamp();
            await Task.Delay(Every, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (_stop.IsCancellationRequested)
            {
                return;
            }

            TimeSpan lag = Stopwatch.GetElapsedTime(before) - Every;
            if (lag > _worstLag)
            {
                _worstLag = lag;
            }

            _mostThreads = Math.Max(_mostThreads, ThreadPool.ThreadCount);
            _mostPending = Math.Max(_mostPending, ThreadPool.PendingWorkItemCount);
            _samples++;
        }
    }
}
