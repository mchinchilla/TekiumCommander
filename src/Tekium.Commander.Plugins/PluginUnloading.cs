namespace Tekium.Commander.Plugins;

/// <summary>Removed from the catalog; its context unloads once nothing references it. Alive after collection means a leak.</summary>
internal readonly record struct PluginUnloading(WeakReference Context);
