using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Probe;

/// <summary>Registers <see cref="ProbeFileSystem"/>.</summary>
public sealed class ProbeModule : ITekiumModule
{
    public string Id => "tekium.probe";

    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddFileSystem(new ProbeFileSystem());
    }
}
