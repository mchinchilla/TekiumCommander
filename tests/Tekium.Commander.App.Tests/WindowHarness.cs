using System.Globalization;
using System.Diagnostics;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Plugins;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.Tests.Localization;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Settings;
using Tekium.Commander.Operations;
using Tekium.Commander.Plugins;

namespace Tekium.Commander.App.Tests;

/// <summary>The real main window over a scripted provider. Use on the headless UI thread only.</summary>
internal sealed class WindowHarness : IDisposable
{
    private readonly PanelViewModel _left;
    private readonly PanelViewModel _right;

    /// <param name="provider">The file system the panels start on.</param>
    /// <param name="start">Where they start.</param>
    /// <param name="languages">Catalogs; the repository's by default.</param>
    /// <param name="plugins">A folder of plugins the window loads once open, as the app does; none by default.</param>
    /// <param name="modules">More modules, loaded after the provider's (a plugin's module, referenced directly).</param>
    public WindowHarness(IFileSystemProvider provider, VfsPath start, LanguageCatalogs? languages = null, string? plugins = null, params ITekiumModule[] modules)
        : this(provider, start, null, languages, plugins, modules)
    {
    }

    /// <param name="provider">The file system the panels start on.</param>
    /// <param name="start">Where they start.</param>
    /// <param name="settings">What Settings starts with, never saved; the defaults when null.</param>
    /// <param name="languages">Catalogs; the repository's by default.</param>
    /// <param name="plugins">A folder of plugins the window loads once open, as the app does; none by default.</param>
    /// <param name="modules">More modules, loaded after the provider's (a plugin's module, referenced directly).</param>
    public WindowHarness(IFileSystemProvider provider, VfsPath start, AppSettings? settings, LanguageCatalogs? languages = null, string? plugins = null, params ITekiumModule[] modules)
        : this(provider, start, settings, null, languages, plugins, modules)
    {
    }

    /// <param name="provider">The file system the panels start on.</param>
    /// <param name="start">Where they start.</param>
    /// <param name="settings">What Settings starts with, never saved; the defaults when null.</param>
    /// <param name="system">The OS UI language the selector's first entry follows; the machine's when null.</param>
    /// <param name="languages">Catalogs; the repository's by default.</param>
    /// <param name="plugins">A folder of plugins the window loads once open, as the app does; none by default.</param>
    /// <param name="modules">More modules, loaded after the provider's (a plugin's module, referenced directly).</param>
    public WindowHarness(IFileSystemProvider provider, VfsPath start, AppSettings? settings, CultureInfo? system, LanguageCatalogs? languages = null, string? plugins = null, params ITekiumModule[] modules)
        : this(provider, StartupTabs.Single(start), settings, system, languages, plugins, modules)
    {
    }

    /// <param name="provider">The file system the panels start on.</param>
    /// <param name="tabs">The tabs the window opens with (docs/adr/0041).</param>
    /// <param name="settings">What Settings starts with, never saved; the defaults when null.</param>
    /// <param name="system">The OS UI language the selector's first entry follows; the machine's when null.</param>
    /// <param name="languages">Catalogs; the repository's by default.</param>
    /// <param name="plugins">A folder of plugins the window loads once open, as the app does; none by default.</param>
    /// <param name="modules">More modules, loaded after the provider's (a plugin's module, referenced directly).</param>
    public WindowHarness(IFileSystemProvider provider, StartupTabs tabs, AppSettings? settings = null, CultureInfo? system = null, LanguageCatalogs? languages = null, string? plugins = null, params ITekiumModule[] modules)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        var catalog = new ModuleCatalog();
        Catalog = catalog;
        catalog.Load(new SingleProviderModule(provider));
        foreach (ITekiumModule module in modules)
        {
            catalog.Load(module);
        }

        _modules = modules;

        RowFormat format = Formats.Invariant();
        _left = new PanelViewModel(catalog, format);
        _right = new PanelViewModel(catalog, format);
        Queue = new OperationQueue(catalog, TimeProvider.System);
        Operations = new OperationsViewModel(Queue, catalog, format.Strings);
        ViewModel = new MainWindowViewModel(_left, _right, Operations, format, languages ?? RepositoryCatalogs.Open(),
            new SettingsViewModel(format.Strings, null, settings ?? AppSettings.Default),
            viewers: new ViewersViewModel(catalog, format))
        {
            SystemLanguage = system ?? CultureInfo.CurrentUICulture,
        };
        AppPlugins? startup = plugins is null ? null : new AppPlugins(new PluginHost(catalog), plugins);
        Plugins = startup;
        Window = new MainWindow(ViewModel, new StartupOptions(tabs.Left.First, Stopwatch.GetTimestamp(), StartupTrace.Off) { Tabs = tabs }, startup)
        {
            Width = 1280,
            Height = 800,
        };
    }

    /// <summary>The modules given, owned from then on: the harness disposes those that hold anything.</summary>
    private readonly ITekiumModule[] _modules;

    public MainWindowViewModel ViewModel { get; }

    public ModuleCatalog Catalog { get; }

    /// <summary>The window's plugins, when the harness was given a plugins folder.</summary>
    public AppPlugins? Plugins { get; }

    public OperationQueue Queue { get; }

    public OperationsViewModel Operations { get; }

    public MainWindow Window { get; }

    /// <summary>
    /// Pumps the UI thread until <paramref name="condition"/> holds; listing and sorting run on the pool. The deadline
    /// only tells a hang from a slow machine: a shared CI runner under load has taken over 10 s for a step that takes
    /// milliseconds here. It is not a performance bound; those live in the benchmarks.
    /// </summary>
    /// <param name="condition">What to wait for.</param>
    /// <param name="state">What the test was waiting on, said when the wait times out.</param>
    public static async Task Until(Func<bool> condition, Func<string>? state = null)
    {
        long start = Stopwatch.GetTimestamp();
        long deadline = start + Stopwatch.Frequency * 30;
        while (!condition())
        {
            if (Stopwatch.GetTimestamp() > deadline)
            {
                throw new TimeoutException(
                    $"UI condition not reached in {Stopwatch.GetElapsedTime(start).TotalSeconds:F1} s. Pool: {ThreadPool.ThreadCount} threads, "
                    + $"{ThreadPool.PendingWorkItemCount} items waiting. {state?.Invoke()}");
            }

            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }

        Dispatcher.UIThread.RunJobs();
    }

    public async Task ShowAsync()
    {
        Window.Show();
        await Until(() => ViewModel.Left.Rows.Count > 0 && ViewModel.Right.Rows.Count > 0);
    }

    public void Dispose()
    {
        Window.Close();
        _left.Dispose();
        _right.Dispose();
        foreach (PanelViewModel tab in ViewModel.AllPanels.ToArray())
        {
            tab.Dispose();   // tabs opened in the test; disposing twice is harmless
        }

        Queue.Dispose();
        foreach (ITekiumModule module in _modules)
        {
            if (module is IAsyncDisposable owned)
            {
                owned.DisposeAsync().AsTask().GetAwaiter().GetResult();   // releases memory only: completes at once
            }
        }
    }
}
