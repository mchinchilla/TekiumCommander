namespace Tekium.Commander.Plugins;

/// <summary>Its code failed while loading (a missing type, an exception in its module): a plugin bug, contained.</summary>
internal readonly record struct PluginFailed(string Id, string Reason);
