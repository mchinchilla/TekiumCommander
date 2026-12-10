using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Operations.Search;

/// <summary>Registers the found files folders (docs/adr/0060).</summary>
internal sealed class FoundModule(FoundFileSystem found) : ITekiumModule
{
    public string Id => "tekium.filesystem.found";

    public void Register(IModuleRegistry registry) => registry.AddFileSystem(found);
}
