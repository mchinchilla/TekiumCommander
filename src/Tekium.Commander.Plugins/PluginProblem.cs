namespace Tekium.Commander.Plugins;

/// <summary>Why a plugin folder was not loaded, before any of its code ran.</summary>
internal enum PluginProblem
{
    MissingManifest,
    MalformedManifest,
    MissingAssembly,

    /// <summary>The assembly is not a .NET assembly, or does not reference the contract.</summary>
    NotAPlugin,
    DuplicateId,
}
