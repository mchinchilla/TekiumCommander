using System.Diagnostics;
using Avalonia;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Plugins;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.Host;

internal static class Program
{
    private static Composition? s_previewComposition;

    [STAThread]
    public static int Main(string[] args)
    {
        long startedAt = Stopwatch.GetTimestamp();
        var options = new StartupOptions(InitialPath(args), startedAt, StartupTrace.FromEnvironment());
        using var composition = new Composition();
        // The left panel starts listing now, on the pool, while the framework starts; the window adopts the result.
        composition.GetService<MainWindowViewModel>().Left.LoadEarly(options.InitialPath);
        return BuildAvaloniaApp(composition, options).StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Avalonia previewer entry point: must be parameterless. The composition lives as long as the previewer.</summary>
    /// <returns>The configured builder.</returns>
    public static AppBuilder BuildAvaloniaApp()
    {
        s_previewComposition ??= new Composition();
        return BuildAvaloniaApp(s_previewComposition, new StartupOptions(InitialPath([]), Stopwatch.GetTimestamp(), StartupTrace.Off));
    }

    private static AppBuilder BuildAvaloniaApp(Composition composition, StartupOptions options) =>
        AppBuilder.Configure(() => new App.App(composition.GetService<MainWindowViewModel>(), options, composition.GetService<AppPlugins>()))
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static VfsPath InitialPath(string[] args) =>
        VfsPath.Local(args.Length > 0
            ? Path.GetFullPath(args[0])
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
}
