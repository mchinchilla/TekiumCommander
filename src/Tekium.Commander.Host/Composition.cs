using Jab;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.FileSystem;

namespace Tekium.Commander.Host;

/// <summary>
/// Compile-time container (Jab): the graph is generated, no reflection at runtime (invariant 1).
/// Built-in modules are listed here; plugins discovered by the ALC host join the same catalog in M4.
/// </summary>
[ServiceProvider]
[Singleton(typeof(ModuleCatalog), Factory = nameof(CreateCatalog))]
[Transient(typeof(PanelViewModel))]
[Singleton(typeof(MainWindowViewModel))]
internal sealed partial class Composition
{
    private static ModuleCatalog CreateCatalog()
    {
        var catalog = new ModuleCatalog();
        ITekiumModule[] builtIn = [new LocalFileSystemModule()];
        foreach (ITekiumModule module in builtIn)
        {
            catalog.Load(module);
        }

        return catalog;
    }
}
