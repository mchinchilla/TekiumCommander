namespace Tekium.Commander.Plugins;

/// <summary>Removed from the catalog; its context unloads once nothing references it. Alive after collection means a leak.</summary>
/// <param name="Context">The plugin's load context, weakly.</param>
/// <param name="ShutdownProblem">
/// Null when the module shut down cleanly; otherwise what went wrong (it threw, or did not finish in time), for the log.
/// Unloading went ahead anyway; a module that did not shut down usually stays in memory.
/// </param>
internal readonly record struct PluginUnloading(WeakReference Context, string? ShutdownProblem = null);
