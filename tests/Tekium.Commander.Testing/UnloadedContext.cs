namespace Tekium.Commander.Testing;

/// <summary>
/// Waits for an unloaded plugin's context to be collected. By time, not by a number of collections: twenty in a row take
/// a few milliseconds, and on a busy machine something may still hold the context for longer than that. One that is
/// really referenced is still alive at the end, and the test says so.
/// </summary>
public static class UnloadedContext
{
    /// <summary>Collections before pausing between them: one or two are enough nearly always.</summary>
    private const int AtOnce = 5;

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(20);

    /// <summary>Collects until <paramref name="context"/> is gone or the time is up; assert on it after.</summary>
    /// <param name="context">What the plugin host returned when it unloaded the plugin.</param>
    /// <param name="pump">Runs before each collection: what the UI thread has pending may hold the context.</param>
    /// <param name="deadline">How long to wait; ten seconds unless given.</param>
    public static void WaitCollected(WeakReference context, Action? pump = null, TimeSpan? deadline = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        long start = TimeProvider.System.GetTimestamp();
        for (int i = 0; context.IsAlive && TimeProvider.System.GetElapsedTime(start) < (deadline ?? Deadline); i++)
        {
            if (i >= AtOnce)
            {
                Thread.Sleep(Pause);
            }

            pump?.Invoke();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
