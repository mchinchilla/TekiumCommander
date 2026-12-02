namespace Tekium.Commander.Benchmarks;

/// <summary>
/// PLAN.md §4. Never raise a budget to make the build pass: investigate the regression (CLAUDE.md).
/// </summary>
internal static class Budgets
{
    /// <summary>Listing 100 000 local entries, port call only. The UI frame is measured in the app (FirstRenderProbe).</summary>
    public static readonly TimeSpan List100k = TimeSpan.FromMilliseconds(200);

    /// <summary>Managed allocations for one cold listing of 100 000 entries (fresh process, empty pools).</summary>
    public const long List100kAllocatedBytes = 8L * 1024 * 1024;
}
