using System.Globalization;
using Jab;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Plugins;
using Tekium.Commander.App.Settings;
using Tekium.Commander.App.Updates;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Localization;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Settings;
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
[Singleton(typeof(AppPlugins), Factory = nameof(CreatePlugins))]
[Singleton(typeof(LanguageCatalogs), Factory = nameof(CreateCatalogs))]
[Singleton(typeof(Strings), Factory = nameof(CreateStrings))]
[Singleton(typeof(RowFormat), Factory = nameof(CreateRowFormat))]
[Singleton(typeof(TimeProvider), Factory = nameof(CreateTime))]
[Singleton(typeof(OperationQueue))]
[Singleton(typeof(OperationsViewModel))]
[Transient(typeof(PanelViewModel))]
[Singleton(typeof(SettingsFile), Factory = nameof(CreateSettingsFile))]
[Singleton(typeof(AppSettings), Factory = nameof(ReadSettings))]
[Singleton(typeof(SettingsViewModel), Factory = nameof(CreateSettings))]
[Singleton(typeof(IAppUpdater), Factory = nameof(CreateUpdater))]
[Singleton(typeof(UpdatesViewModel), Factory = nameof(CreateUpdates))]
[Singleton(typeof(ViewersViewModel))]
[Singleton(typeof(MainWindowViewModel))]
internal sealed partial class Composition
{
    private static TimeProvider CreateTime() => TimeProvider.System;

    /// <summary>The user's catalogs ahead of the bundled ones (docs/adr/0025 §2).</summary>
    private static LanguageCatalogs CreateCatalogs() => LanguageCatalogs.ForUser(DataDirectory());

    /// <summary>
    /// UI language as picked in the toolbar, or the OS's when none was (docs/adr/0029); numbers and dates always from
    /// the OS regional format (docs/adr/0009).
    /// </summary>
    private static Strings CreateStrings(LanguageCatalogs catalogs, AppSettings settings)
    {
        var strings = new Strings(CultureInfo.CurrentCulture);
        (CultureInfo language, PoCatalog? catalog) = catalogs.ForStartup(settings.Language, CultureInfo.CurrentUICulture);
        if (catalog is not null)
        {
            strings.Use(language, catalog);
        }

        return strings;
    }

    private static SettingsFile CreateSettingsFile() => new(Path.Combine(DataDirectory(), "settings.json"));

    /// <summary>Read before the first frame and before the first listing: look, language, hidden files (docs/adr/0028, 0029).</summary>
    private static AppSettings ReadSettings(SettingsFile file) => file.ReadOrDefaults();

    /// <summary>With the build's version and commit, as packaging stamped it in the runtimeconfig (docs/adr/0046).</summary>
    private static SettingsViewModel CreateSettings(Strings strings, SettingsFile file, AppSettings settings) =>
        new(strings, file, settings) { Version = AppContext.GetData("Tekium.Version") as string };

    /// <summary>
    /// Where updates come from (docs/adr/0032), first that is set: TEKIUM_UPDATE_FEED (for testing an update end to end:
    /// any URL or folder), the user's https address in settings.json, the https address built in at publish. None: no
    /// update is ever looked for.
    /// </summary>
    private static VelopackUpdater CreateUpdater(AppSettings settings) =>
        new VelopackUpdater(
            Environment.GetEnvironmentVariable("TEKIUM_UPDATE_FEED") is { Length: > 0 } test ? test
            : settings.UpdateFeed
            ?? (AppContext.GetData("Tekium.UpdateFeed") is string built && SettingsCodec.IsUpdateFeed(built) ? built : null));

    private static UpdatesViewModel CreateUpdates(Strings strings, IAppUpdater updater, SettingsViewModel settings, OperationsViewModel operations, TimeProvider time) =>
        new(strings, updater, settings, operations, new UpdateCheckLog(Path.Combine(DataDirectory(), "last-update-check")), time);

    private static RowFormat CreateRowFormat(Strings strings) => new(strings, CultureInfo.CurrentCulture);

    /// <summary>The bundled plugins, then the user's: a user's copy never shadows a bundled id (docs/adr/0025 §2).</summary>
    private static AppPlugins CreatePlugins(ModuleCatalog catalog) =>
        new(new PluginHost(catalog), Path.Combine(AppContext.BaseDirectory, "plugins"), Path.Combine(DataDirectory(), "plugins"));

    /// <summary>
    /// Modules keep what they store between sessions under the app's data folder, one folder each; questions they ask
    /// are declined until the window attaches (docs/adr/0022).
    /// </summary>
    private static ModuleCatalog CreateCatalog()
    {
        var catalog = new ModuleCatalog(new PromptRelay(), Path.Combine(DataDirectory(), "modules"));
        ITekiumModule[] builtIn = [new LocalFileSystemModule()];
        foreach (ITekiumModule module in builtIn)
        {
            catalog.Load(module);
        }

        return catalog;
    }

    /// <summary>
    /// Where the app keeps its own data, by OS convention: <c>~/Library/Application Support</c> on macOS,
    /// <c>%APPDATA%</c> on Windows, <c>$XDG_DATA_HOME</c> (by default <c>~/.local/share</c>) elsewhere. Created on demand.
    /// </summary>
    private static string DataDirectory()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string root = OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Application Support")
            : OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data ? data
            : Path.Combine(home, ".local", "share");
        return Path.Combine(root, "TekiumCommander");
    }
}
