using Tekium.Commander.Operations.Comparing;

namespace Tekium.Commander.Operations.Tests;

/// <summary>Records what a comparison says about its progress, and can act on each chunk.</summary>
internal sealed class ComparisonProbe(Action? onCompared = null) : IComparisonProgress
{
    /// <summary>The size told, or null before it was.</summary>
    public long? Size { get; private set; }

    /// <summary>The bytes compared so far after each chunk, added up.</summary>
    public List<long> Totals { get; } = [];

    public void Sized(long bytes) => Size = bytes;

    public void Compared(long bytes)
    {
        Totals.Add((Totals.Count == 0 ? 0 : Totals[^1]) + bytes);
        onCompared?.Invoke();
    }
}
