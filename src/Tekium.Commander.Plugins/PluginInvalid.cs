namespace Tekium.Commander.Plugins;

/// <summary>The folder is not a loadable plugin; none of its code ran.</summary>
internal readonly record struct PluginInvalid(string Folder, PluginProblem Problem);
