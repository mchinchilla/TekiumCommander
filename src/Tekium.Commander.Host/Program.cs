using System.Diagnostics;
using Avalonia;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Plugins;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Settings;
using Velopack;

namespace Tekium.Commander.Host;

internal static class Program
{
    private static Composition? s_previewComposition;

    [STAThread]
    public static int Main(string[] args)
    {
        long startedAt = Stopwatch.GetTimestamp();
        // Velopack's install, update and uninstall hooks (docs/adr/0030): it runs the hook and ends the process here, so
        // its arguments are never taken for a folder. Only then: on a normal start Run() cost 20 ms (198 ms the first
        // time). Updates install on restart or exit, not at start, and get their own locator (docs/adr/0032).
        if (IsInstallerHook(args))
        {
            VelopackApp.Build().Run();
        }
        using var composition = new Composition();
        // The saved tabs, or one a side at home; a folder given here takes the left tab on screen (docs/adr/0041).
        AppSettings settings = composition.GetService<AppSettings>();
        StartupTabs tabs = StartupTabs.Plan(settings.LeftTabs, settings.RightTabs, Argument(args), Home);
        var options = new StartupOptions(tabs.Left.First, startedAt, StartupTrace.FromEnvironment()) { Tabs = tabs };
        // The left panel starts listing now, on the pool, while the framework starts; the window adopts the result.
        composition.GetService<MainWindowViewModel>().Left.LoadEarly(options.InitialPath);
        return BuildAvaloniaApp(composition, options).StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Avalonia previewer entry point: must be parameterless. The composition lives as long as the previewer.</summary>
    /// <returns>The configured builder.</returns>
    public static AppBuilder BuildAvaloniaApp()
    {
        s_previewComposition ??= new Composition();
        return BuildAvaloniaApp(s_previewComposition, new StartupOptions(Home, Stopwatch.GetTimestamp(), StartupTrace.Off));
    }

    private static AppBuilder BuildAvaloniaApp(Composition composition, StartupOptions options) =>
        AppBuilder.Configure(() => new App.App(composition.GetService<MainWindowViewModel>(), options, composition.GetService<AppPlugins>()))
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    /// <summary>The arguments Velopack's installer and updater start the app with (--veloapp-install and the like).</summary>
    private static bool IsInstallerHook(string[] args) =>
        args.Length > 0 && (args[0].StartsWith("--veloapp-", StringComparison.Ordinal) || args[0].StartsWith("--squirrel-", StringComparison.Ordinal));

    private static VfsPath Home => VfsPath.Local(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    private static VfsPath? Argument(string[] args) => args.Length > 0 ? VfsPath.Local(Path.GetFullPath(args[0])) : null;
}
