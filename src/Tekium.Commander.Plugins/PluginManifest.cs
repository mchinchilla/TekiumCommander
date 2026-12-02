namespace Tekium.Commander.Plugins;

/// <summary>
/// <c>tekium-plugin.json</c>, next to the plugin's assembly. Read before loading any code, so an incompatible plugin is
/// refused without running it (docs/adr/0007).
/// </summary>
internal sealed class PluginManifest
{
    /// <summary>Also the id its module reports; unique among loaded plugins.</summary>
    public string? Id { get; init; }

    /// <summary>File name of the main assembly, in the plugin's folder.</summary>
    public string? Assembly { get; init; }

    /// <summary>Full name of the type implementing <c>ITekiumModule</c>, with a public parameterless constructor.</summary>
    public string? Module { get; init; }

    /// <summary>Contract version the plugin was built against.</summary>
    public int ContractMajor { get; init; }

    /// <inheritdoc cref="ContractMajor"/>
    public int ContractMinor { get; init; }
}
