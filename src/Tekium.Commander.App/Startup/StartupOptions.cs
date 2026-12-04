using Tekium.Commander.Abstractions;

namespace Tekium.Commander.App.Startup;

/// <summary>What the host decided before the UI exists.</summary>
/// <param name="InitialPath">Directory the left panel opens on: its tab on screen (docs/adr/0041).</param>
/// <param name="StartedAt"><see cref="System.Diagnostics.Stopwatch"/> timestamp taken first thing in <c>Main</c>.</param>
/// <param name="Trace">Startup measurement mode.</param>
internal sealed record StartupOptions(VfsPath InitialPath, long StartedAt, StartupTrace Trace)
{
    /// <summary>The tabs to open with; by default one a side at <see cref="InitialPath"/>.</summary>
    public StartupTabs Tabs { get; init; } = StartupTabs.Single(InitialPath);
}
