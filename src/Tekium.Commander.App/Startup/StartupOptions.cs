using Tekium.Commander.Abstractions;

namespace Tekium.Commander.App.Startup;

/// <summary>What the host decided before the UI exists.</summary>
/// <param name="InitialPath">Directory the panel opens on.</param>
/// <param name="StartedAt"><see cref="System.Diagnostics.Stopwatch"/> timestamp taken first thing in <c>Main</c>.</param>
/// <param name="Trace">Startup measurement mode.</param>
internal sealed record StartupOptions(VfsPath InitialPath, long StartedAt, StartupTrace Trace);
