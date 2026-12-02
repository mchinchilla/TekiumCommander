using System.Globalization;
using Jab;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Operations;
using Tekium.Commander.Plugins;

namespace Tekium.Commander.Host;

/// <summary>
/// Compile-time container (Jab): the graph is generated, no reflection at runtime (invariant 1).
/// Built-in modules are listed here; plugins from <c>plugins/</c> next to the executable join the same catalog after the
/// first frame (docs/adr/0018).
/// </summary>
[ServiceProvider]
[Singleton(typeof(ModuleCatalog), Factory = nameof(CreateCatalog))]
[Singleton(typeof(PluginStartup), Factory = nameof(CreatePlugins))]
[Singleton(typeof(LanguageCatalogs), Factory = nameof(CreateCatalogs))]
[Singleton(typeof(Strings), Factory = nameof(CreateStrings))]
[Singleton(typeof(RowFormat), Factory = nameof(CreateRowFormat))]
[Singleton(typeof(TimeProvider), Factory = nameof(CreateTime))]
[Singleton(typeof(OperationQueue))]
[Singleton(typeof(OperationsViewModel))]
[Transient(typeof(PanelViewModel))]
[Singleton(typeof(MainWindowViewModel))]
internal sealed partial class Composition
{
    private static TimeProvider CreateTime() => TimeProvider.System;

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

    private static PluginStartup CreatePlugins(ModuleCatalog catalog) =>
        new(new PluginHost(catalog), Path.Combine(AppContext.BaseDirectory, "plugins"));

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
