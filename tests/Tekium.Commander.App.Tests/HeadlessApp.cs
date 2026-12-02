using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;

namespace Tekium.Commander.App.Tests;

/// <summary>Minimal headless application: the Fluent theme provides the ListBox template and its virtualizing panel.</summary>
internal sealed class HeadlessApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
