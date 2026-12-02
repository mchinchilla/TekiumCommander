using System.Globalization;
using Jab;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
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
[Singleton(typeof(LanguageCatalogs), Factory = nameof(CreateCatalogs))]
[Singleton(typeof(Strings), Factory = nameof(CreateStrings))]
[Singleton(typeof(RowFormat), Factory = nameof(CreateRowFormat))]
[Transient(typeof(PanelViewModel))]
[Singleton(typeof(MainWindowViewModel))]
internal sealed partial class Composition
{
    private static LanguageCatalogs CreateCatalogs() => LanguageCatalogs.NextToExecutable();

    /// <summary>UI language from the OS; numbers and dates from the OS regional format (docs/adr/0009).</summary>
    private static Strings CreateStrings(LanguageCatalogs catalogs)
    {
        var strings = new Strings(CultureInfo.CurrentCulture);
        CultureInfo language = CultureInfo.CurrentUICulture;
        if (catalogs.Load(language) is { } catalog)
        {
            strings.Use(language, catalog);
        }

        return strings;
    }

    private static RowFormat CreateRowFormat(Strings strings) => new(strings, CultureInfo.CurrentCulture);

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
