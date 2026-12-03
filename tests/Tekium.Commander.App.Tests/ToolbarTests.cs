using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// The toolbar (docs/adr/0033): hidden unless asked for and then not built at all; shown, its buttons in their fixed
/// order act on the active panel, and the strip keeps its height so nothing below jumps when it appears.
/// </summary>
public sealed class ToolbarTests
{
    private static readonly AppSettings Shown = AppSettings.Default with { Toolbar = ToolbarSettings.Default with { Visible = true } };

    [Fact]
    public async Task HiddenByDefaultAndNothingBuilt()
    {
        int built = await InWindow(null, harness => Task.FromResult(Toolbar(harness).Children.Count));

        Assert.Equal(0, built);
    }

    [Fact]
    public async Task ShownItHasEveryButtonInOrderWithAHairlineBetweenGroups()
    {
        string[] items = await InWindow(Shown, harness => Task.FromResult(Toolbar(harness).Children
            .Select(c => c is Button b ? b.Name! : "|").ToArray()));

        Assert.Equal(
            ["ToolBack", "ToolForward", "ToolUp", "ToolRefresh", "|", "ToolCopy", "ToolMove", "ToolNewFolder", "ToolDelete", "|", "ToolUndo"],
            items);
    }

    [Fact]
    public async Task OnlyTheChosenButtonsAndNoEmptyGroup()
    {
        AppSettings settings = AppSettings.Default with { Toolbar = new ToolbarSettings(true, false, ToolbarButtons.Copy | ToolbarButtons.Undo) };

        (string[] items, int labels) = await InWindow(settings, harness =>
        {
            StackPanel toolbar = Toolbar(harness);
            return Task.FromResult((
                toolbar.Children.Select(c => c is Button b ? b.Name! : "|").ToArray(),
                toolbar.GetVisualDescendants().OfType<TextBlock>().Count()));
        });

        Assert.Equal(["ToolCopy", "|", "ToolUndo"], items);
        Assert.Equal(0, labels);
    }

    [Fact]
    public async Task TheStripKeepsItsHeightWhenTheToolbarAppears()
    {
        (double hidden, double shown) = await InWindow(null, async harness =>
        {
            double before = Strip(harness).Bounds.Height;
            harness.ViewModel.Settings.ToolbarVisible = true;
            await WindowHarness.Until(() => Toolbar(harness).Children.Count > 0);
            await WindowHarness.Until(() => true);
            return (before, Strip(harness).Bounds.Height);
        });

        Assert.Equal(hidden, shown);
    }

    [Fact]
    public async Task SettingsChangesApplyAtOnce()
    {
        (int shown, int hidden) = await InWindow(Shown, async harness =>
        {
            int count = Toolbar(harness).Children.Count;
            harness.ViewModel.Settings.ToolbarOptions.Single(o => o.Button == ToolbarButtons.Undo).IsOn = false;
            harness.ViewModel.Settings.ToolbarVisible = false;
            await WindowHarness.Until(() => true);
            return (count, Toolbar(harness).Children.Count);
        });

        Assert.Equal(11, shown);
        Assert.Equal(0, hidden);
    }

    [Fact]
    public async Task UpActsOnTheActivePanelAndTheRowsKeepTheKeyboard()
    {
        var provider = new ScriptedProvider();
        var beta = Tekium.Commander.Abstractions.VfsPath.Local(Listings.Under("beta"));
        provider.Answer(new Listed(Listings.With(beta, "inner.txt")));
        provider.Answer(new Listed(Listings.With(beta, "inner.txt")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));

        (string location, bool rowsFocused) = await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, beta, Shown);
                await harness.ShowAsync();
                Button up = Toolbar(harness).Children.OfType<Button>().Single(b => b.Name == "ToolUp");

                up.Command!.Execute(null);
                up.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await WindowHarness.Until(() => harness.ViewModel.Left.Location == Listings.Here.Path && harness.ViewModel.Left.Rows.Count == 2);
                await WindowHarness.Until(() => harness.Window.FocusManager?.GetFocusedElement() is ListBoxItem);
                return (harness.ViewModel.Left.Location, harness.Window.FocusManager?.GetFocusedElement() is ListBoxItem);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(Listings.Here.Path, location);
        Assert.True(rowsFocused);
    }

    [Fact]
    public async Task CtrlOrCmdRReadsTheFolderAgain()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt", "b.txt")));

        int rows = await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                RawInputModifiers command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                harness.Window.KeyPressQwerty(PhysicalKey.R, command);
                harness.Window.KeyReleaseQwerty(PhysicalKey.R, command);
                Dispatcher.UIThread.RunJobs();
                await WindowHarness.Until(() => harness.ViewModel.Left.Rows.Count == 3);
                return harness.ViewModel.Left.Rows.Count;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(3, rows);   // "..", a.txt, b.txt
    }

    [Fact]
    public async Task TheStripsMenuHidesAndShowsIt()
    {
        (string hideHeader, bool afterHide, string showHeader) = await InWindow(Shown, async harness =>
        {
            MenuItem toggle = harness.Window.FindControl<MenuItem>("ToolbarToggleItem")!;
            string first = (string)toggle.Header!;
            toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            await WindowHarness.Until(() => true);
            return (first, harness.ViewModel.Settings.ToolbarVisible, (string)toggle.Header!);
        });

        Assert.Equal("Hide the toolbar", hideHeader);
        Assert.False(afterHide);
        Assert.Equal("Show the toolbar", showHeader);
    }

    private static StackPanel Toolbar(WindowHarness harness) => harness.Window.FindControl<StackPanel>("ToolbarPanel")!;

    private static Border Strip(WindowHarness harness) => harness.Window.FindControl<Border>("TopStrip")!;

    private static Task<T> InWindow<T>(AppSettings? settings, Func<WindowHarness, Task<T>> act)
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "docs/", "a.txt")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "docs/", "a.txt")));
        return KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here, settings);
                await harness.ShowAsync();
                return await act(harness);
            },
            TestContext.Current.CancellationToken);
    }
}
