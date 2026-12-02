using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// Headless application with the app's own theme (Fluent, dark, brand tokens and styles from Themes/), rendered with
/// Skia so frames can be captured as images.
/// </summary>
internal sealed class HeadlessApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null) { Source = new Uri("avares://Tekium.Commander.App/Themes/Brand.axaml") });
        Styles.Add(new StyleInclude((Uri?)null) { Source = new Uri("avares://Tekium.Commander.App/Themes/BrandStyles.axaml") });
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
