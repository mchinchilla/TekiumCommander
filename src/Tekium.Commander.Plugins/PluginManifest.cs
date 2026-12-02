namespace Tekium.Commander.Plugins;

/// <summary>
/// <c>tekium-plugin.json</c>, next to the plugin's assembly. Read before loading any code. The contract version is not
/// here: it is read from the assembly's own reference to the contract, which the compiler wrote (docs/adr/0015).
/// </summary>
internal sealed class PluginManifest
{
    /// <summary>Also the id its module reports; unique among loaded plugins.</summary>
    public string? Id { get; init; }

    /// <summary>File name of the main assembly, in the plugin's folder.</summary>
    public string? Assembly { get; init; }

    /// <summary>Full name of the type implementing <c>ITekiumModule</c>, with a public parameterless constructor.</summary>
    public string? Module { get; init; }
}
