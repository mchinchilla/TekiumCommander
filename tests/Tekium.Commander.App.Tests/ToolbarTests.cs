using Avalonia;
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
            ["ToolBack", "ToolForward", "ToolUp", "ToolRefresh", "ToolConnections", "ToolSearch", "|", "ToolCopy", "ToolMove", "ToolRename", "ToolNewFolder", "ToolDelete", "|", "ToolPack", "ToolUnpack", "ToolTestArchives", "|", "ToolCompareContent", "|", "ToolUndo"],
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

        Assert.Equal(20, shown);
        Assert.Equal(0, hidden);
    }

    /// <summary>docs/adr/0053: the button asks what Shift+F6 asks, about the entry under the cursor, and renames it.</summary>
    [Fact]
    public async Task TheRenameButtonRenamesTheEntryUnderTheCursor()
    {
        var fs = new Tekium.Commander.Testing.MemoryFileSystem();
        fs.AddDirectory("/here");
        fs.AddFile("/here/notes.txt", "n");

        string offered = await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(fs, fs.Path("/here"), Shown);
                await harness.ShowAsync();
                Window window = harness.Window;
                harness.ViewModel.Left.SelectedIndex = 1;   // notes.txt
                Snapshots.Save(window, "toolbar-rename");
                Click(harness, "ToolRename");
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                Window dialog = window.OwnedWindows[0];
                TextBox box = dialog.FindControl<TextBox>("InputBox")!;
                await WindowHarness.Until(() => box.IsFocused);
                string text = box.Text ?? string.Empty;
                box.SelectionStart = 0;
                box.SelectionEnd = 5;
                dialog.KeyTextInput("ideas");
                dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0 && fs.Exists("/here/ideas.txt"));
                return text;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal("notes.txt", offered);
        Assert.False(fs.Exists("/here/notes.txt"));
    }

    [Fact]
    public async Task TheSearchButtonOpensFindFiles()
    {
        // docs/adr/0059: Alt+F7 had no button; it sits beside the navigation buttons, the toolbar's first group.
        bool opened = await InWindow(Shown, async harness =>
        {
            Click(harness, "ToolSearch");
            await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });
            harness.Window.Search!.Close();
            return true;
        });

        Assert.True(opened);
    }

    [Fact]
    public async Task TheConnectionsButtonOpensTheConnectionsWindow()
    {
        // docs/adr/0052: the saved servers, beside the navigation buttons.
        bool opened = await InWindow(Shown, async harness =>
        {
            Snapshots.Save(harness.Window, "toolbar-connections");
            Click(harness, "ToolConnections");
            await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<Views.ConnectionsWindow>().Any());
            Views.ConnectionsWindow window = harness.Window.OwnedWindows.OfType<Views.ConnectionsWindow>().Single();
            window.Close();
            return true;
        });

        Assert.True(opened);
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
                Click(harness, "ToolUp");
                await WindowHarness.Until(() => harness.ViewModel.Left.Location == Listings.Here.Path && harness.ViewModel.Left.Rows.Count == 2);
                await WindowHarness.Until(() => harness.Window.FocusManager?.GetFocusedElement() is ListBoxItem);
                return (harness.ViewModel.Left.Location, harness.Window.FocusManager?.GetFocusedElement() is ListBoxItem);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(Listings.Here.Path, location);
        Assert.True(rowsFocused);
    }

    /// <summary>
    /// A real click, pointer down and up: the question the button asks keeps the keyboard, the answer is typed into it,
    /// and the rows get the keyboard back once it closes.
    /// </summary>
    [Fact]
    public async Task AClickedNewFolderAsksWithTheKeyboardInItsQuestion()
    {
        var fs = new Tekium.Commander.Testing.MemoryFileSystem();
        fs.AddDirectory("/here");
        fs.AddFile("/here/a.txt", "a");

        (bool boxFocused, bool rowsFocused) = await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(fs, fs.Path("/here"), Shown);
                await harness.ShowAsync();
                Window window = harness.Window;
                Click(harness, "ToolNewFolder");
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                Window dialog = window.OwnedWindows[0];
                TextBox box = dialog.FindControl<TextBox>("InputBox")!;
                await WindowHarness.Until(() => box.IsFocused);
                for (int i = 0; i < 20; i++)
                {
                    Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                    await Task.Delay(10);
                }

                bool inBox = box.IsFocused;
                box.SelectAll();
                dialog.KeyTextInput("made");
                dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0 && fs.Exists("/here/made"));
                await WindowHarness.Until(() => window.FocusManager?.GetFocusedElement() is ListBoxItem);
                return (inBox, window.FocusManager?.GetFocusedElement() is ListBoxItem);
            },
            TestContext.Current.CancellationToken);

        Assert.True(boxFocused);
        Assert.True(rowsFocused);
    }

    /// <summary>
    /// The archive buttons run what Alt+F5, Alt+F9 and Alt+Shift+F9 run. On a plain file, with no archive module here,
    /// each answers in a dialog: no packer, not an archive.
    /// </summary>
    [Theory]
    [InlineData("ToolPack")]
    [InlineData("ToolUnpack")]
    [InlineData("ToolTestArchives")]
    public async Task AClickedArchiveButtonRunsItsCommand(string name)
    {
        var fs = new Tekium.Commander.Testing.MemoryFileSystem();
        fs.AddDirectory("/here");
        fs.AddFile("/here/a.txt", "a");

        bool asked = await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(fs, fs.Path("/here"), Shown);
                await harness.ShowAsync();
                Window window = harness.Window;
                window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);   // off "..", onto a.txt
                window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Click(harness, name);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                window.OwnedWindows[0].Close();
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0);
                return true;
            },
            TestContext.Current.CancellationToken);

        Assert.True(asked);
    }

    /// <summary>Short of room the labels go, last first, and the tooltips keep the names; with room again they come back.</summary>
    [Fact]
    public async Task ANarrowWindowDropsTheLabelsAndNeverCoversTheOptions()
    {
        (bool narrowLabels, double toolbarEnd, double optionsStart, bool wideLabels) = await InWindow(Shown, async harness =>
        {
            Window window = harness.Window;
            Func<string> state = () => $"window {window.Bounds.Width}, strip {window.FindControl<Control>("TopGrid")!.Bounds.Width}, "
                + $"options {window.FindControl<Control>("ViewOptions")!.Bounds.Width}, toolbar {Toolbar(harness).Bounds.Width}, "
                + $"labels {Labels(harness).Count()} shown {Labels(harness).Count(l => l.IsVisible)}";
            window.Width = 760;
            await WindowHarness.Until(() => Labels(harness).All(l => !l.IsVisible), state);
            Control options = window.FindControl<Control>("ViewOptions")!;
            // Not even the icons fit at this width: what is past the panel's end is clipped (ClipToBounds), not drawn.
            StackPanel toolbar = Toolbar(harness);
            double end = toolbar.ClipToBounds ? toolbar.TranslatePoint(new Point(toolbar.Bounds.Width, 0), window)!.Value.X : double.MaxValue;
            double start = options.TranslatePoint(default, window)!.Value.X;
            bool narrow = Labels(harness).Any(l => l.IsVisible);
            window.Width = 1800;   // every label of the fifteen buttons fits; 1600 did until Find files joined
            await WindowHarness.Until(() => Labels(harness).All(l => l.IsVisible), state);
            return (narrow, end, start, Labels(harness).All(l => l.IsVisible));
        });

        Assert.False(narrowLabels);
        Assert.True(toolbarEnd <= optionsStart, $"toolbar ends at {toolbarEnd}, options start at {optionsStart}");
        Assert.True(wideLabels);
    }

    [Fact]
    public async Task UndoIsGreyedUntilThereIsSomethingToUndo()
    {
        bool enabled = await InWindow(Shown, harness =>
            Task.FromResult(Toolbar(harness).Children.OfType<Button>().Single(b => b.Name == "ToolUndo").IsEffectivelyEnabled));

        Assert.False(enabled);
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

    /// <summary>A real click: pointer down and up at the button's centre.</summary>
    private static void Click(WindowHarness harness, string name)
    {
        Button button = Toolbar(harness).Children.OfType<Button>().Single(b => b.Name == name);
        Point center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), harness.Window)!.Value;
        harness.Window.MouseDown(center, MouseButton.Left);
        harness.Window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static StackPanel Toolbar(WindowHarness harness) => harness.Window.FindControl<StackPanel>("ToolbarPanel")!;

    private static IEnumerable<TextBlock> Labels(WindowHarness harness) => Toolbar(harness).GetVisualDescendants().OfType<TextBlock>();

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
