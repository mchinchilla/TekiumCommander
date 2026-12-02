namespace Tekium.Commander.Plugins;

/// <summary>Why a plugin folder was not loaded, before any of its code ran.</summary>
internal enum PluginProblem
{
    MissingManifest,
    MalformedManifest,
    MissingAssembly,
    DuplicateId,
}
