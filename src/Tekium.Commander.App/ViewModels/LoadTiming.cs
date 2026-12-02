using System.Diagnostics;

namespace Tekium.Commander.App.ViewModels;

/// <summary><see cref="Stopwatch"/> timestamps of one navigation: start, listing back, sorted view ready, rows presented.</summary>
internal readonly record struct LoadTiming(long Started, long Listed, long Sorted, long Presented)
{
    public double ListMilliseconds => Stopwatch.GetElapsedTime(Started, Listed).TotalMilliseconds;

    public double SortMilliseconds => Stopwatch.GetElapsedTime(Listed, Sorted).TotalMilliseconds;

    public double PresentMilliseconds => Stopwatch.GetElapsedTime(Sorted, Presented).TotalMilliseconds;
}
