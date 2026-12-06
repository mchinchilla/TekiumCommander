using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Views;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// What the look must keep (docs/adr/0027): the monospaced slot really is OpenMono, its bold really is its own face,
/// no file name or path is drawn with ligatures, and rows keep their height. With TEKIUM_SNAPSHOT_DIR set, it also
/// saves the states worth looking at after a restyle.
/// </summary>
public sealed class AppearanceTests
{
    private const string Arrows = "a->b != c.txt";

    [Fact]
    public Task TheMonospacedSlotIsOpenMono() => UiThread.Run(() =>
    {
        GlyphTypeface regular = Face(MonoFamily(), FontWeight.Normal);

        Assert.Equal("OpenMono", regular.TypographicFamilyName);
        Assert.Equal(FontSimulations.None, regular.FontSimulations);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ItsSemiBoldIsItsOwnFaceNotASimulation() => UiThread.Run(() =>
    {
        GlyphTypeface semiBold = Face(MonoFamily(), FontWeight.SemiBold);

        Assert.Equal("OpenMono", semiBold.TypographicFamilyName);
        Assert.Equal(FontWeight.SemiBold, semiBold.Weight);
        Assert.Equal(FontSimulations.None, semiBold.FontSimulations);
        return Task.CompletedTask;
    });

    [Fact]
    public Task WithItsDefaultFeaturesOpenMonoWouldJoinArrows() => UiThread.Run(() =>
    {
        // Shows the ligature check below can fail: left alone, OpenMono draws "->" with other glyphs.
        GlyphTypeface face = Face(MonoFamily(), FontWeight.Normal);

        Assert.False(DrawnAsTyped(face, null, "->"));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task NoNameOrPathIsDrawnWithLigatures()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, Arrows)));
        provider.Answer(new Listed(Listings.With(Listings.Here, Arrows)));

        var wrong = new List<string>();
        await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                Window window = harness.Window;

                TextBlock name = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "a->b != c");
                TextBlock size = window.GetVisualDescendants().OfType<TextBlock>()
                    .First(t => t.Text is { Length: > 0 } && t.Text.EndsWith("bytes", StringComparison.Ordinal));
                TextBox location = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "LocationBox");
                TextPresenter typed = location.GetVisualDescendants().OfType<TextPresenter>().First();

                Check("name", Face(name.FontFamily, name.FontWeight), name.FontFeatures);
                Check("size", Face(size.FontFamily, size.FontWeight), size.FontFeatures);
                Check("location", Face(typed.FontFamily, typed.FontWeight), typed.GetValue(TextElement.FontFeaturesProperty));
                Assert.Equal("OpenMono", Face(size.FontFamily, size.FontWeight).TypographicFamilyName);
                Assert.Equal("OpenMono", Face(typed.FontFamily, typed.FontWeight).TypographicFamilyName);
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.Empty(wrong);

        void Check(string what, GlyphTypeface face, FontFeatureCollection? features)
        {
            foreach (string text in (string[])["->", "!=", "==", "<=", "www", "fi", "3x4"])
            {
                if (!DrawnAsTyped(face, features, text))
                {
                    wrong.Add($"{what} ({face.FamilyName}): '{text}'");
                }
            }
        }
    }

    [Fact]
    public async Task RowsKeepTheirHeight()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "docs/", Arrows, "README.md")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "docs/", Arrows, "README.md")));

        double[] heights = await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                await WindowHarness.Until(() => true);
                return harness.Window.GetVisualDescendants().OfType<ListBoxItem>().Select(row => row.Bounds.Height).Distinct().ToArray();
            },
            TestContext.Current.CancellationToken);

        Assert.Equal([22.0], heights);
    }

    /// <summary>The states a restyle has to get right, saved as PNG when TEKIUM_SNAPSHOT_DIR is set.</summary>
    [Fact]
    public async Task SnapshotsOfTheStatesThatMatter()
    {
        string[] names = ["docs/", "src/", "a->b 3x4.txt", "build.sh", "notes != final.md", "README.md"];
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));

        await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                var left = harness.ViewModel.Left;
                Window window = harness.Window;

                // Right panel inactive, its cursor on a normal row.
                harness.ViewModel.Right.SelectedIndex = 2;

                // Marks on build.sh and README.md, cursor on a normal row.
                Press(window, PhysicalKey.ArrowDown);
                Press(window, PhysicalKey.ArrowDown);
                Press(window, PhysicalKey.ArrowDown);
                Press(window, PhysicalKey.ArrowDown);
                Press(window, PhysicalKey.Insert);
                Press(window, PhysicalKey.ArrowDown);
                Press(window, PhysicalKey.Insert);
                Press(window, PhysicalKey.ArrowUp);
                Press(window, PhysicalKey.ArrowUp);
                await WindowHarness.Until(() => true);
                Snapshots.Save(window, "rows-cursor");

                // Cursor on a marked row.
                Press(window, PhysicalKey.ArrowDown);
                Press(window, PhysicalKey.ArrowDown);
                await WindowHarness.Until(() => true);
                Snapshots.Save(window, "rows-cursor-on-mark");

                // Typing ahead: a hit, then a miss.
                window.KeyTextInput("n");
                window.KeyTextInput("o");
                await WindowHarness.Until(() => left.TypedText == "no");
                Snapshots.Save(window, "typeahead-hit");
                window.KeyTextInput("x");
                await WindowHarness.Until(() => left.TypedMissing);
                Snapshots.Save(window, "typeahead-miss");
                Press(window, PhysicalKey.Escape);

                // A dialog: the new folder name.
                Press(window, PhysicalKey.F7);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                var dialog = Assert.IsType<DialogWindow>(window.OwnedWindows[0]);
                await WindowHarness.Until(() => true);
                Snapshots.Save(dialog, "dialog-new-folder");
                Press(dialog, PhysicalKey.Escape);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0);

                // Select by pattern (docs/adr/0050): its hint is long, and must wrap, not widen the dialog.
                window.KeyTextInput("+");
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                var select = Assert.IsType<DialogWindow>(window.OwnedWindows[0]);
                await WindowHarness.Until(() => true);
                Snapshots.Save(select, "dialog-select-pattern");
                Press(select, PhysicalKey.Escape);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0);

                // The toolbar shown (docs/adr/0033), then Settings over the window.
                harness.ViewModel.Settings.ToolbarVisible = true;
                await WindowHarness.Until(() => true);
                Snapshots.Save(window, "toolbar");
                window.KeyPressQwerty(PhysicalKey.Comma, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                Window settings = window.OwnedWindows[0];
                await WindowHarness.Until(() => true);
                Snapshots.Save(settings, "settings");
                Press(settings, PhysicalKey.Escape);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
                return 0;
            },
            TestContext.Current.CancellationToken);
    }

    private static FontFamily MonoFamily()
    {
        Assert.True(Application.Current!.TryFindResource("TcMonoFont", out object? found));
        return Assert.IsType<FontFamily>(found);
    }

    private static GlyphTypeface Face(FontFamily family, FontWeight weight)
    {
        Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(family, FontStyle.Normal, weight), out GlyphTypeface? face));
        return face!;
    }

    /// <summary>Whether <paramref name="text"/> shapes to one glyph per character, each the font's own for it.</summary>
    private static bool DrawnAsTyped(GlyphTypeface face, FontFeatureCollection? features, string text)
    {
        var options = new TextShaperOptions(face, 13, 0, CultureInfo.InvariantCulture, 0, 0, features);
        using ShapedBuffer shaped = TextShaper.Current.ShapeText(text.AsMemory(), options);
        if (shaped.Length != text.Length)
        {
            return false;
        }

        for (int i = 0; i < text.Length; i++)
        {
            if (!face.CharacterToGlyphMap.TryGetGlyph(text[i], out ushort own) || shaped[i].GlyphIndex != own)
            {
                return false;
            }
        }

        return true;
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        if (window.IsVisible)   // Esc closes a dialog before the key comes back up
        {
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
