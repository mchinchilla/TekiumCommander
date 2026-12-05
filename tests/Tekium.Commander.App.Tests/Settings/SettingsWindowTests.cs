using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Tests.Localization;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests.Settings;

/// <summary>The Settings screen and what it changes on the windows (docs/adr/0028). Nothing here is saved to disk.</summary>
public sealed class SettingsWindowTests
{
    private static readonly string[] Names = ["docs/", "src/", "build.sh", "notes.md", "README.md"];

    [Theory]
    [InlineData(0, 20.0)]   // compact
    [InlineData(1, 22.0)]   // normal
    [InlineData(2, 26.0)]   // comfortable
    public async Task EachDensityHasItsRowHeight(int density, double height)
    {
        var settings = new AppSettings(AppearanceSettings.Default with { Density = (RowDensity)density });

        double[] heights = await InWindow(settings, harness => Task.FromResult(RowHeights(harness.Window)));

        Assert.Equal([height], heights);
    }

    [Fact]
    public async Task TheDefaultsOverrideNothing()
    {
        int overrides = await InWindow(null, harness => Task.FromResult(harness.Window.Resources.Count));

        Assert.Equal(0, overrides);
    }

    [Fact]
    public async Task SquareCornersReachPanelsRowsControlsAndDialogs()
    {
        var settings = new AppSettings(AppearanceSettings.Default with { Corners = CornerStyle.Square });

        List<string> rounded = await InWindow(settings, async harness =>
        {
            Window window = harness.Window;
            var found = new List<string>();
            Check(found, "panel", window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("panel")).CornerRadius);
            Check(found, "row", window.GetVisualDescendants().OfType<ListBoxItem>().First()
                .GetVisualDescendants().OfType<ContentPresenter>().First().CornerRadius);
            Check(found, "path box", window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "LocationBox").CornerRadius);

            Press(window, PhysicalKey.F7);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
            Window dialog = window.OwnedWindows[0];
            await WindowHarness.Until(() => true);
            Check(found, "dialog button", dialog.GetVisualDescendants().OfType<Button>().First().CornerRadius);
            Press(dialog, PhysicalKey.Escape);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
            return found;
        });

        Assert.Empty(rounded);

        static void Check(List<string> found, string what, CornerRadius radius)
        {
            if (radius != default)
            {
                found.Add($"{what}: {radius}");
            }
        }
    }

    [Fact]
    public async Task OpensWithCommandCommaChangesLiveAndClosesWithEscape()
    {
        (double[] before, double[] during, bool typing, bool backOnRows, int owned) = await InWindow(null, async harness =>
        {
            Window window = harness.Window;
            double[] first = RowHeights(window);

            Press(window, PhysicalKey.Comma, RawInputModifiers.Meta);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
            var settings = Assert.IsType<SettingsWindow>(window.OwnedWindows[0]);
            bool startedSearch = harness.ViewModel.Left.IsTypingAhead;

            harness.ViewModel.Settings.DensityIndex = (int)RowDensity.Comfortable;
            await WindowHarness.Until(() => RowHeights(window) is [26.0]);
            double[] changed = RowHeights(window);

            Press(settings, PhysicalKey.Escape);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
            await WindowHarness.Until(() => window.FocusManager?.GetFocusedElement() is ListBoxItem);
            return (first, changed, startedSearch, window.FocusManager?.GetFocusedElement() is ListBoxItem, window.OwnedWindows.Count);
        });

        Assert.Equal([22.0], before);
        Assert.Equal([26.0], during);
        Assert.False(typing);
        Assert.True(backOnRows);
        Assert.Equal(0, owned);
    }

    /// <summary>What packing leaves out is macOS metadata: elsewhere the section is not there (docs/adr/0047).</summary>
    [Fact]
    public async Task ThePackingSectionShowsOnMacOSOnly()
    {
        (bool shown, bool? dsStore) = await InWindow(null, async harness =>
        {
            Window window = harness.Window;
            Press(window, PhysicalKey.Comma, RawInputModifiers.Control);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
            Window settings = window.OwnedWindows[0];
            bool visible = settings.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "PackingPanel").IsVisible;
            bool? checkedBox = settings.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "PackDsStoreBox").IsChecked;

            Press(settings, PhysicalKey.Escape);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
            return (visible, checkedBox);
        });

        Assert.Equal(OperatingSystem.IsMacOS(), shown);
        Assert.True(dsStore);
    }

    [Fact]
    public async Task ItsTextsFollowALanguageSwitch()
    {
        (string? english, string? spanish) = await InWindow(null, async harness =>
        {
            Window window = harness.Window;
            Press(window, PhysicalKey.Comma, RawInputModifiers.Control);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
            Window settings = window.OwnedWindows[0];
            string? before = settings.Title;

            CultureInfo es = CultureInfo.GetCultureInfo("es");
            harness.ViewModel.Strings.Use(es, RepositoryCatalogs.Open().Load(es));
            Dispatcher.UIThread.RunJobs();
            string? after = settings.Title;

            Press(settings, PhysicalKey.Escape);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
            return (before, after);
        });

        Assert.Equal("Settings", english);
        Assert.Equal("Configuración", spanish);
    }

    [Fact]
    public async Task AQuestionStillShowsWhileSettingsIsOpen()
    {
        int shown = await InWindow(null, async harness =>
        {
            Window window = harness.Window;
            Press(window, PhysicalKey.Comma, RawInputModifiers.Meta);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
            Window settings = window.OwnedWindows[0];

            Task asked = harness.ViewModel.NewFolder();
            await WindowHarness.Until(() => window.OwnedWindows.Count == 2 && window.OwnedWindows[1].IsVisible);
            int count = window.OwnedWindows.Count;
            Window dialog = window.OwnedWindows[1];
            Press(dialog, PhysicalKey.Escape);
            await asked;
            settings.Activate();   // the system's part: the window under the closed question is active again
            Dispatcher.UIThread.RunJobs();
            Press(settings, PhysicalKey.Escape);
            await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
            return count;
        });

        Assert.Equal(2, shown);
    }

    [Fact]
    public async Task ARefusedMaterialLeavesTheWindowSolidAndSaysSo()
    {
        // The headless platform grants no transparency, as a system without a compositor would.
        var settings = new AppSettings(AppearanceSettings.Default with { Material = WindowMaterial.Blurred });

        (bool refused, IBrush? background, bool panelOverridden) = await InWindow(settings, harness =>
        {
            Window window = harness.Window;
            Assert.True(Application.Current!.TryGetResource("TcInkBrush", null, out object? ink));
            return Task.FromResult((harness.ViewModel.Settings.MaterialRefused, ReferenceEquals(window.Background, ink) ? window.Background : null,
                window.Resources.ContainsKey("TcPanelBrush")));
        });

        Assert.True(refused);
        Assert.NotNull(background);
        Assert.False(panelOverridden);
    }

    [Fact]
    public async Task TheRefusedNoticeFollowsEveryChange()
    {
        (bool blurred, bool solid, bool translucent) = await InWindow(null, harness =>
        {
            var settings = harness.ViewModel.Settings;
            settings.MaterialIndex = (int)WindowMaterial.Blurred;
            bool afterBlurred = settings.MaterialRefused;
            settings.MaterialIndex = (int)WindowMaterial.Solid;
            bool afterSolid = settings.MaterialRefused;
            settings.MaterialIndex = (int)WindowMaterial.Translucent;
            return Task.FromResult((afterBlurred, afterSolid, settings.MaterialRefused));
        });

        Assert.True(blurred);
        Assert.False(solid);
        Assert.True(translucent);
    }

    [Fact]
    public async Task RowsHaveTheKeyboardAfterAQuestionStartedWithoutIt()
    {
        // The F-key buttons start an operation without the keyboard path's refocus; a refresh behind the question
        // leaves the keyboard alone, so closing the question must give it back to the rows.
        (bool onRow, int moved) = await InWindow(null, async harness =>
        {
            Window window = harness.Window;
            harness.ViewModel.Left.SelectedIndex = 2;   // a file: on ".." there is nothing to copy
            Dispatcher.UIThread.RunJobs();
            Task copy = harness.ViewModel.Copy();
            await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
            Window dialog = window.OwnedWindows[0];
            Task reload = harness.ViewModel.Left.ReloadAsync();
            await WindowHarness.Until(() => reload.IsCompleted);
            Press(dialog, PhysicalKey.Escape);
            await copy;
            await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
            Dispatcher.UIThread.RunJobs();
            bool focused = window.FocusManager?.GetFocusedElement() is ListBoxItem;
            int before = harness.ViewModel.Left.SelectedIndex;
            Press(window, PhysicalKey.ArrowDown);
            return (focused, harness.ViewModel.Left.SelectedIndex - before);
        });

        Assert.True(onRow);
        Assert.Equal(1, moved);
    }

    /// <summary>With TEKIUM_SNAPSHOT_DIR set: the screen both ways, and the main window square and compact.</summary>
    [Fact]
    public async Task SnapshotsOfTheScreenAndOfASquareCompactWindow()
    {
        var settings = new AppSettings(new AppearanceSettings(WindowMaterial.Solid, CornerStyle.Square, RowDensity.Compact));

        await InWindow(settings, async harness =>
        {
            Window window = harness.Window;
            Snapshots.Save(window, "square-compact");
            foreach ((FlowDirection direction, string name) in (ReadOnlySpan<(FlowDirection, string)>)[(FlowDirection.LeftToRight, "settings-ltr"), (FlowDirection.RightToLeft, "settings-rtl")])
            {
                window.FlowDirection = direction;
                Press(window, PhysicalKey.Comma, RawInputModifiers.Meta);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                Window screen = window.OwnedWindows[0];
                await WindowHarness.Until(() => true);
                Snapshots.Save(screen, name);
                Press(screen, PhysicalKey.Escape);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
            }

            return 0;
        });
    }

    private static async Task<T> InWindow<T>(AppSettings? settings, Func<WindowHarness, Task<T>> act)
    {
        var provider = new ScriptedProvider();
        for (int i = 0; i < 3; i++)
        {
            provider.Answer(new Listed(Listings.With(Listings.Here, Names)));
        }

        return await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here, settings);
                await harness.ShowAsync();
                await WindowHarness.Until(() => harness.Window.GetVisualDescendants().OfType<ListBoxItem>().Any());
                return await act(harness);
            },
            TestContext.Current.CancellationToken);
    }

    private static double[] RowHeights(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        return window.GetVisualDescendants().OfType<ListBoxItem>().Select(row => row.Bounds.Height).Distinct().ToArray();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        if (window.IsVisible)   // Esc closes a window before the key comes back up
        {
            window.KeyReleaseQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
