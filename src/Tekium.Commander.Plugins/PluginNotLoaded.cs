namespace Tekium.Commander.Plugins;

/// <summary>No plugin with that id is loaded.</summary>
internal readonly record struct PluginNotLoaded(string Id);
