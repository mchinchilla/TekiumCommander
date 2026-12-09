namespace Tekium.Commander.Benchmarks;

/// <summary>
/// PLAN.md §4. Never raise a budget to make the build pass: investigate the regression (CLAUDE.md).
/// </summary>
internal static class Budgets
{
    /// <summary>
    /// Names-only listing plus filter and sort, before the first frame: what is left of the 200 ms "hasta primer
    /// render" budget of PLAN.md §4 after presenting and the frame (~35 ms, FirstRenderProbe) and the in-app overhead
    /// over this benchmark (~20 ms, measured in M2: docs/adr/0009). The first render is the names look
    /// (docs/adr/0012). Derived, not tuned: do not raise it.
    /// </summary>
    public static readonly TimeSpan NamesAndSort100k = TimeSpan.FromMilliseconds(140);

    /// <summary>
    /// Copying one 1 GB file through the engine, as a fraction of the native <c>cp</c> throughput on the same machine
    /// and volume (PLAN.md §4). Ratio of the median times; do not lower it.
    /// </summary>
    public const double Copy1GbVersusCp = 0.85;

    /// <summary>
    /// One keystroke of typing ahead over 100 000 rows with no match (docs/adr/0026): it runs on the UI thread, so it
    /// must fit in one frame at 60 Hz. Derived, not tuned: do not raise it.
    /// </summary>
    public static readonly TimeSpan TypeAheadMiss100k = TimeSpan.FromMilliseconds(16);

    /// <summary>Managed allocations for one cold listing of 100 000 entries (fresh process, empty pools).</summary>
    public const long List100kAllocatedBytes = 8L * 1024 * 1024;

    /// <summary>
    /// Find files by name (docs/adr/0059): <c>find -name</c>'s time over the engine's on the same warm tree. Measured
    /// 3.6× on macOS; one thread alone gives 1.1×, so this fails if the walk stops running folders in parallel. Do not
    /// lower it.
    /// </summary>
    public const double SearchNamesVersusFind = 2.0;

    /// <summary>
    /// Find files by text (docs/adr/0059): <c>grep -rlF</c>'s time over the engine's on the same warm tree. Measured
    /// 3.1× on macOS. Do not lower it.
    /// </summary>
    public const double SearchTextVersusGrep = 2.0;
}
