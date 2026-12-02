using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Tests.Localization;
using Tekium.Commander.App.ViewModels;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// Invariant 10 on the real window: switching to a right-to-left language mirrors the layout without touching views.
/// Set TEKIUM_SNAPSHOT_DIR to also save the rendered frames as PNG (to look at the UI without launching it).
/// </summary>
public sealed class LayoutTests : IDisposable
{
    private readonly string _languages = Directory.CreateTempSubdirectory("tekium-lang-").FullName;

    public LayoutTests()
    {
        File.Copy(Path.Join(RepositoryCatalogs.Directory, "es.po"), Path.Join(_languages, "es.po"));
        // A test-only right-to-left catalog: Arabic plural rule, two keys. Not shipped.
        File.WriteAllText(Path.Join(_languages, "ar.po"), """
            msgid ""
            msgstr ""
            "Language: ar\n"
            "Plural-Forms: nplurals=6; plural=(n==0 ? 0 : n==1 ? 1 : n==2 ? 2 : n%100>=3 && n%100<=10 ? 3 : n%100>=11 ? 4 : 5);\n"

            msgctxt "panel.column.name"
            msgid "Name"
            msgstr "الاسم"

            msgctxt "panel.column.size"
            msgid "Size"
            msgstr "الحجم"
            """);
    }

    [Fact]
    public async Task RightToLeftLanguageMirrorsTheLayout()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "src/", "docs/", "README.md", "build.sh")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "src/", "docs/", "README.md", "build.sh")));

        (bool ltrNameLeftOfSize, FlowDirection direction, bool rtlNameRightOfSize, FlowDirection pathDirection, string nameHeader) =
            await KeyboardTests.Session().Dispatch(
                async () =>
                {
                    using var harness = new WindowHarness(provider, Listings.Here, new LanguageCatalogs(_languages));
                    await harness.ShowAsync();
                    harness.ViewModel.LoadLanguages();
                    Snapshot(harness.Window, "ltr-en");
                    bool ltr = X(harness.Window, "Name") < X(harness.Window, "Size");

                    harness.ViewModel.SelectedLanguage = Option(harness.ViewModel, "es");
                    await WindowHarness.Until(() => harness.ViewModel.Strings.PanelColumnName == "Nombre");
                    Snapshot(harness.Window, "ltr-es");

                    harness.ViewModel.SelectedLanguage = Option(harness.ViewModel, "ar");
                    await WindowHarness.Until(() => harness.Window.FlowDirection == FlowDirection.RightToLeft);
                    Snapshot(harness.Window, "rtl-ar");
                    string header = harness.ViewModel.Strings.PanelColumnName;
                    bool rtl = X(harness.Window, header) > X(harness.Window, harness.ViewModel.Strings.PanelColumnSize);
                    TextBox location = harness.Window.GetVisualDescendants().OfType<TextBox>().First(box => box.Name == "LocationBox");
                    return (ltr, harness.Window.FlowDirection, rtl, location.FlowDirection, header);
                },
                TestContext.Current.CancellationToken);

        Assert.True(ltrNameLeftOfSize);
        Assert.Equal(FlowDirection.RightToLeft, direction);
        Assert.Equal("الاسم", nameHeader);
        Assert.True(rtlNameRightOfSize);
        Assert.Equal(FlowDirection.LeftToRight, pathDirection);
    }

    public void Dispose() => Directory.Delete(_languages, recursive: true);

    private static LanguageOption Option(MainWindowViewModel viewModel, string name) =>
        viewModel.Languages.First(option => option.Culture.Name == name);

    /// <summary>Window x of the first header text that reads <paramref name="text"/> (left panel).</summary>
    private static double X(Window window, string text)
    {
        TextBlock block = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text);
        return block.TranslatePoint(new Point(block.Bounds.Width / 2, 0), window)!.Value.X;
    }

    private static void Snapshot(Window window, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("TEKIUM_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Join(directory, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
