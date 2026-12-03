using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Tekium.Commander.App.Plugins;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;

namespace Tekium.Commander.App;

internal sealed partial class App(MainWindowViewModel mainWindow, StartupOptions options, AppPlugins? plugins = null) : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(mainWindow, options, plugins);
            // A downloaded update is installed once the app has ended (docs/adr/0032).
            desktop.Exit += (_, _) => mainWindow.Updates?.ApplyOnExit();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
