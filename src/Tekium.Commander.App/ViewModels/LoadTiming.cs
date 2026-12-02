using System.Diagnostics;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// <see cref="Stopwatch"/> timestamps of one navigation: start, listing back, sorted view ready (both on the pool),
/// rows presented (on the UI thread, so "present" includes waiting for it).
/// <paramref name="Provisional"/>: what was presented is the names-only first look; the full listing follows.
/// </summary>
internal readonly record struct LoadTiming(long Started, long Listed, long Sorted, long Presented, bool Provisional)
{
    public double ListMilliseconds => Stopwatch.GetElapsedTime(Started, Listed).TotalMilliseconds;

    public double SortMilliseconds => Stopwatch.GetElapsedTime(Listed, Sorted).TotalMilliseconds;

    public double PresentMilliseconds => Stopwatch.GetElapsedTime(Sorted, Presented).TotalMilliseconds;
}
