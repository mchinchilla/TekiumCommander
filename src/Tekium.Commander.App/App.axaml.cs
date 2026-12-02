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
        }

        base.OnFrameworkInitializationCompleted();
    }
}
