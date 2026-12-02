namespace Tekium.Commander.Benchmarks;

/// <summary>
/// PLAN.md §4. Never raise a budget to make the build pass: investigate the regression (CLAUDE.md).
/// </summary>
internal static class Budgets
{
    /// <summary>Listing 100 000 local entries, port call only. The UI frame is measured in the app (FirstRenderProbe).</summary>
    public static readonly TimeSpan List100k = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// List plus filter and sort, before the first frame: what is left of the 200 ms "hasta primer render" budget of
    /// PLAN.md §4 after presenting and the frame (~35 ms, FirstRenderProbe) and the in-app overhead over this
    /// benchmark (~20 ms, measured in M2: docs/adr/0009). Derived, not tuned: do not raise it.
    /// </summary>
    public static readonly TimeSpan ListAndSort100k = TimeSpan.FromMilliseconds(140);

    /// <summary>Managed allocations for one cold listing of 100 000 entries (fresh process, empty pools).</summary>
    public const long List100kAllocatedBytes = 8L * 1024 * 1024;
}
