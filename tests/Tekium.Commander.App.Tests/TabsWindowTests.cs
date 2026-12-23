using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>A panel's tabs on the real window (docs/adr/0041): Ctrl/Cmd+T, Ctrl/Cmd+W, Ctrl+Tab, clicks and restoring.</summary>
public sealed class TabsWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-tabs-").FullName;

    public TabsWindowTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "alpha"));
        Directory.CreateDirectory(Path.Combine(_folder, "beta"));
        File.WriteAllText(Path.Combine(_folder, "beta", "inner.txt"), "x");
        using ZipArchive zip = ZipFile.Open(Path.Combine(_folder, "a.zip"), ZipArchiveMode.Create);
        using StreamWriter entry = new(zip.CreateEntry("docs/readme.txt").Open());
        entry.Write("hello");
    }

    private VfsPath Folder => VfsPath.Local(_folder);

    private VfsPath Beta => VfsPath.Local(Path.Combine(_folder, "beta"));

    [Fact]
    public Task CtrlTOpensATabAtTheSameFolderWithItsOwnPlaceAndCtrlWClosesIt() => UiThread.Run(async () =>
    {
        using var harness = new WindowHarness(Local(), Folder);
        await harness.ShowAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel first = vm.Left;
        ItemsControl strip = harness.Window.FindControl<ItemsControl>("LeftTabStrip")!;
        Assert.False(strip.IsVisible);   // one tab: no strip

        await PressAsync(harness, PhysicalKey.T, Command);
        PanelViewModel second = vm.Left;
        Assert.NotSame(first, second);
        Assert.Equal([first, second], vm.LeftTabs.Tabs);
        Assert.True(strip.IsVisible);
        Assert.True(second.IsActive && second.IsCurrentTab && !first.IsActive && !first.IsCurrentTab);
        await WindowHarness.Until(() => second.Path == Folder && second.Rows.Count > 0);

        await second.LoadAsync(Beta);
        Assert.Equal("beta", second.TabTitle);
        Snapshots.Save(harness.Window, "tabs");

        await PressAsync(harness, PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(first, vm.Left);
        Assert.Equal(Folder, first.Path);
        await PressAsync(harness, PhysicalKey.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Same(second, vm.Left);
        Assert.Equal(Beta, second.Path);

        // Each tab has its own history: Alt+Left in the second goes back to where it started, not into the first's.
        await second.BackAsync();
        Assert.Equal(Folder, second.Path);

        await PressAsync(harness, PhysicalKey.W, Command);
        Assert.Same(first, vm.Left);
        Assert.Single(vm.LeftTabs.Tabs);
        Assert.False(strip.IsVisible);
        Assert.True(first.IsActive);

        // The last tab stays, and so does the window.
        await PressAsync(harness, PhysicalKey.W, Command);
        Assert.Same(first, vm.Left);
        Assert.True(harness.Window.IsVisible);
    });

    [Fact]
    public Task ClickingATabOnTheOtherSideShowsItAndMakesThatSideActive() => UiThread.Run(async () =>
    {
        using var harness = new WindowHarness(Local(), Folder);
        await harness.ShowAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel right = vm.Right;
        await PressAsync(harness, PhysicalKey.Tab);
        await PressAsync(harness, PhysicalKey.T, Command);
        await WindowHarness.Until(() => vm.Right.Rows.Count > 0);
        await PressAsync(harness, PhysicalKey.Tab);
        Assert.True(vm.Left.IsActive);

        Button tab = harness.Window.FindControl<ItemsControl>("RightTabStrip")!.GetVisualDescendants().OfType<Button>().First();
        tab.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent, tab));
        await WindowHarness.Until(() => vm.Right.Rows.Count > 0);

        Assert.Same(right, vm.Right);
        Assert.Same(right, vm.Active);
        Assert.True(right.IsActive && !vm.Left.IsActive);
    });

    [Fact]
    public Task RestoredTabsReadNothingUntilShownAndAGoneFolderOpensAtItsParent() => UiThread.Run(async () =>
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        VfsPath beta = VfsPath.Local(Listings.Under("beta"));
        VfsPath gone = VfsPath.Local(Listings.Under("beta", "gone"));
        var tabs = new StartupTabs(new SideStart([Listings.Here, gone], 0, Listings.Here, null), StartupTabs.Single(Listings.Here).Right);

        using var harness = new WindowHarness(provider, tabs);
        await harness.ShowAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel restored = vm.LeftTabs.Tabs[1];

        Assert.Equal(2, provider.RequestCount);
        Assert.True(restored.IsDeferred);
        Assert.Equal(("gone", gone), (restored.TabTitle, restored.Path));

        provider.Answer(new NotFound());
        provider.Answer(new Listed(Listings.With(beta, "inner.txt")));
        await vm.SelectTabAsync(restored);
        await WindowHarness.Until(() => restored.Rows.Count == 2);

        Assert.Equal([gone, beta], provider.Requests.Skip(2));
        Assert.Equal(beta, restored.Path);
        Assert.False(restored.IsDeferred);

        // Kept on switching, and again on closing with where each tab ended up.
        Assert.Equal([Listings.Here, gone], vm.Settings.LeftTabs?.Locations);
        harness.Window.Close();
        Assert.Equal([Listings.Here, beta], vm.Settings.LeftTabs?.Locations);
        Assert.Equal(1, vm.Settings.LeftTabs?.Current);
    });

    [Fact]
    public Task ASavedFolderThatIsGoneOpensAtItsParentOnScreen() => UiThread.Run(async () =>
    {
        var provider = new ScriptedProvider();
        VfsPath gone = VfsPath.Local(Listings.Under("gone"));
        provider.Answer(new NotFound());
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        var tabs = new StartupTabs(new SideStart([gone], 0, gone, null), StartupTabs.Single(Listings.Here).Right);

        using var harness = new WindowHarness(provider, tabs);
        await harness.ShowAsync();

        Assert.Equal(Listings.Here, harness.ViewModel.Left.Path);
        Assert.Equal(gone, provider.Requests[0]);
    });

    [Fact]
    public Task SwitchingTabsKeepsEachOnesCursorAndMarks() => UiThread.Run(async () =>
    {
        using var harness = new WindowHarness(Local(), Folder);
        await harness.ShowAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel first = vm.Left;
        await first.Completed;
        Assert.Equal(["..", "alpha", "beta", "a.zip"], first.Rows.Select(row => row.Name));
        await PressAsync(harness, PhysicalKey.ArrowDown);
        await PressAsync(harness, PhysicalKey.ArrowDown);   // on "beta"
        await PressAsync(harness, PhysicalKey.Insert);      // marks it, on to "a.zip"
        Assert.Equal(("a.zip", 1), (first.Rows[first.SelectedIndex].Name, first.MarkedCount));

        await PressAsync(harness, PhysicalKey.T, Command);
        PanelViewModel second = vm.Left;
        await WindowHarness.Until(() => second.Rows.Count == 4);
        await PressAsync(harness, PhysicalKey.ArrowDown);
        await PressAsync(harness, PhysicalKey.Tab, RawInputModifiers.Control);
        await WindowHarness.Until(() => first.State.Value is Panels.PanelReady);

        Assert.Same(first, vm.Left);
        Assert.Equal(("a.zip", 1), (first.Rows[first.SelectedIndex].Name, first.MarkedCount));
        Assert.Equal(1, second.SelectedIndex);
        await PressAsync(harness, PhysicalKey.ArrowUp);
        Assert.Equal("beta", first.Rows[first.SelectedIndex].Name);
    });

    [Fact]
    public Task CtrlTabOnATabStillListingDoesNotListItAgain() => UiThread.Run(async () =>
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        using var harness = new WindowHarness(provider, Listings.Here);
        await harness.ShowAsync();
        MainWindowViewModel vm = harness.ViewModel;
        TaskCompletionSource<ListResult> slow = provider.AnswerLater();

        await PressAsync(harness, PhysicalKey.T, Command);
        PanelViewModel tab = vm.Left;
        Assert.Equal(Listings.Here, tab.Path);   // its place before its listing arrives
        Assert.Equal(2, vm.Settings.LeftTabs?.Locations.Count);
        provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));   // the first tab, shown again
        await PressAsync(harness, PhysicalKey.Tab, RawInputModifiers.Control);
        await PressAsync(harness, PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(tab, vm.Left);
        await provider.WaitForRequestsAsync(4);

        slow.SetResult(new Listed(Listings.With(Listings.Here, "beta/")));
        await WindowHarness.Until(() => tab.Rows.Count == 2);
        Assert.Equal(4, provider.RequestCount);
    });

    [Fact]
    public Task AClosedTabListsNothingWhenAnOperationThatEndsAsksItTo() => UiThread.Run(async () =>
    {
        var provider = new ScriptedProvider();
        for (int i = 0; i < 4; i++)
        {
            provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));   // left, right, the new tab, the first again
        }

        using var harness = new WindowHarness(provider, Listings.Here);
        await harness.ShowAsync();
        await PressAsync(harness, PhysicalKey.T, Command);
        PanelViewModel tab = harness.ViewModel.Left;
        await WindowHarness.Until(() => tab.Rows.Count > 0);
        int asked = provider.RequestCount;

        await PressAsync(harness, PhysicalKey.W, Command);
        await provider.WaitForRequestsAsync(asked + 1);   // the tab shown again lists its folder
        await tab.ReloadAsync();   // what an operation started from the closed one does once it ends

        Assert.Equal(asked + 1, provider.RequestCount);
    });

    [Fact]
    public Task UnloadingTheArchivesPluginTakesATabNotOnScreenOutOfTheZip() => UiThread.Run(async () =>
    {
        using var harness = new WindowHarness(Local(), Folder, plugins: Path.Combine(AppContext.BaseDirectory, "viewer-plugins"));
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        harness.Catalog.TryGetArchiveScheme("a.zip", out string? scheme);
        VfsPath zip = VfsPath.Local(Path.Combine(_folder, "a.zip"));
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel first = vm.Left;

        await vm.NewTabAsync();
        PanelViewModel inside = vm.Left;
        await inside.LoadAsync(VfsPath.Inside(zip, scheme!) with { Path = "/docs" });
        await WindowHarness.Until(() => inside.Rows.Count == 2);
        await vm.SelectTabAsync(first);
        await WindowHarness.Until(() => first.Rows.Count > 0);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", vm);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;
        await WindowHarness.Until(() => inside.Path == Folder);
        scheme = null;
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "a tab not on screen kept the archives plugin's context");
        Assert.Same(first, vm.Left);
    });

    [Fact]
    public Task DraggingATabPutsItWhereItIsDroppedAndShowsNoOther() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await ThreeTabsAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel shown = vm.Left;
        PanelViewModel[] tabs = [.. vm.LeftTabs.Tabs];
        await PressAsync(harness, PhysicalKey.Tab);
        Assert.Same(vm.Right, vm.Active);

        // The first after the last, dropped on the free part; the line shows on the last one's far edge meanwhile.
        Point from = At(harness, tabs[0], 0.5);
        Point free = Free(harness, "LeftTabStrip");
        harness.Window.MouseDown(from, MouseButton.Left);
        harness.Window.MouseMove(new Point(from.X + 10, from.Y));
        harness.Window.MouseMove(free);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("dragging", TabButton(harness, tabs[0]).Classes);
        Assert.Contains("dropafter", Container(harness, tabs[2]).Classes);
        Snapshots.Save(harness.Window, "tabs-dragging");
        harness.Window.MouseUp(free, MouseButton.Left);
        Settle(harness);

        Assert.Equal([tabs[1], tabs[2], tabs[0]], vm.LeftTabs.Tabs);
        Assert.Same(shown, vm.Left);
        Assert.Same(vm.Right, vm.Active);   // a drop is not a click
        Assert.Equal([.. vm.LeftTabs.Tabs.Select(tab => tab.Path)], vm.Settings.LeftTabs!.Locations);
        Assert.Equal(2, vm.Settings.LeftTabs.Current);
        Assert.DoesNotContain(tabs, tab => TabButton(harness, tab).Classes.Contains("dragging")
            || Container(harness, tab).Classes.Any(name => name is "dropbefore" or "dropafter"));

        // Back to the front.
        Drag(harness, At(harness, tabs[0], 0.5), At(harness, tabs[1], 0.2));
        Assert.Equal(tabs, vm.LeftTabs.Tabs);

        // Where it already is, and out of the strip: nothing moves.
        Drag(harness, At(harness, tabs[0], 0.2), At(harness, tabs[1], 0.2));
        Drag(harness, At(harness, tabs[0], 0.5), new Point(from.X, from.Y + 200));
        Assert.Equal(tabs, vm.LeftTabs.Tabs);
        Assert.Same(shown, vm.Left);

        // A click after all that is still a click.
        Point click = At(harness, tabs[1], 0.3);
        harness.Window.MouseDown(click, MouseButton.Left);
        harness.Window.MouseUp(click, MouseButton.Left);
        await WindowHarness.Until(() => ReferenceEquals(vm.Left, tabs[1]) && ReferenceEquals(vm.Active, tabs[1]));
    });

    [Fact]
    public Task ADoubleClickOnTheFreePartOfTheStripOpensATabAtItsEnd() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await ThreeTabsAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel[] tabs = [.. vm.LeftTabs.Tabs];
        await PressAsync(harness, PhysicalKey.Tab);   // the right side is the active one

        Point free = Free(harness, "LeftTabStrip");
        Click(harness, free);
        Settle(harness);
        Assert.Equal(3, vm.LeftTabs.Tabs.Count);
        Click(harness, free);
        await WindowHarness.Until(() => vm.LeftTabs.Tabs.Count == 4 && vm.Left.Rows.Count > 0);

        // Last, though the tab on screen was the first; at its folder, shown, and its side active.
        Assert.Equal(tabs, vm.LeftTabs.Tabs.Take(3));
        Assert.Same(vm.LeftTabs.Tabs[3], vm.Left);
        Assert.Same(vm.Left, vm.Active);
        Assert.Equal(tabs[0].Path, vm.Left.Path);
        Assert.Single(vm.RightTabs.Tabs);
    });

    [Fact]
    public Task ADoubleClickOnATabOpensNoOther() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await ThreeTabsAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel second = vm.LeftTabs.Tabs[1];

        Point at = At(harness, second, 0.3);
        Click(harness, at);
        Click(harness, at);
        await WindowHarness.Until(() => ReferenceEquals(vm.Left, second) && second.Rows.Count > 0);
        Settle(harness);

        Assert.Equal(3, vm.LeftTabs.Tabs.Count);
    });

    [Fact]
    public Task ATabDroppedOnTheOtherPanelGoesThereWithItsMarksAndHistory() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await ThreeTabsAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel[] tabs = [.. vm.LeftTabs.Tabs];
        PanelViewModel right = vm.Right;
        await tabs[0].LoadAsync(Beta);
        await tabs[0].BackAsync();
        await WindowHarness.Until(() => tabs[0].Path == Folder && tabs[0].Rows.Count == 4);
        await PressAsync(harness, PhysicalKey.Home);
        await PressAsync(harness, PhysicalKey.ArrowDown);
        await PressAsync(harness, PhysicalKey.Insert);
        Assert.Equal(1, tabs[0].MarkedCount);
        Assert.Same(tabs[0], vm.Active);

        // The right side has one tab, so no strip: its panel takes it, last.
        FilePanel panel = harness.Window.FindControl<FilePanel>("RightPanel")!;
        Point over = panel.TranslatePoint(new Point(panel.Bounds.Width / 2, panel.Bounds.Height / 2), harness.Window)!.Value;
        Point from = At(harness, tabs[0], 0.5);
        harness.Window.MouseDown(from, MouseButton.Left);
        harness.Window.MouseMove(new Point(from.X + 10, from.Y));
        harness.Window.MouseMove(over);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("tabdrop", panel.Classes);
        Snapshots.Save(harness.Window, "tabs-dragging-across");
        harness.Window.MouseUp(over, MouseButton.Left);
        await WindowHarness.Until(() => tabs[1].Rows.Count > 0 && tabs[0].State.Value is Panels.PanelReady);
        Settle(harness);

        Assert.DoesNotContain("tabdrop", panel.Classes);
        Assert.Equal([tabs[1], tabs[2]], vm.LeftTabs.Tabs);
        Assert.Equal([right, tabs[0]], vm.RightTabs.Tabs);
        Assert.Same(tabs[1], vm.Left);   // the one after it shows where it was
        Assert.Same(tabs[0], vm.Right);
        Assert.Same(tabs[0], vm.Active);
        Assert.Same(vm.Left, vm.Inactive);
        Assert.Equal([tabs[0]], vm.AllPanels.Where(tab => tab.IsActive));
        Assert.Equal([tabs[1], tabs[0]], vm.AllPanels.Where(tab => tab.IsCurrentTab));
        Assert.Equal(1, tabs[0].MarkedCount);
        Assert.Equal([Folder, Folder], vm.Settings.RightTabs!.Locations);
        Assert.Equal((2, 1), (vm.Settings.LeftTabs!.Locations.Count, vm.Settings.RightTabs.Current));
        await tabs[0].ForwardAsync();
        Assert.Equal(Beta, tabs[0].Path);
    });

    [Fact]
    public Task ATabDroppedOnTheOtherStripGoesWhereItLandsAndASideKeepsItsLastTab() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await ThreeTabsAsync();
        MainWindowViewModel vm = harness.ViewModel;
        PanelViewModel[] tabs = [.. vm.LeftTabs.Tabs];
        PanelViewModel right = vm.Right;
        await vm.MoveTabAcrossAsync(tabs[2], vm.RightTabs, 1);
        Settle(harness);
        Assert.Equal([right, tabs[2]], vm.RightTabs.Tabs);
        Assert.Same(tabs[0], vm.Left);   // it was not on screen: the left side shows what it did

        // Between the two of the right strip; the left strip hides with one tab left.
        Drag(harness, At(harness, tabs[1], 0.4), At(harness, tabs[2], 0.2));
        await WindowHarness.Until(() => tabs[1].State.Value is Panels.PanelReady);
        Settle(harness);
        Assert.Equal([right, tabs[1], tabs[2]], vm.RightTabs.Tabs);
        Assert.Same(tabs[1], vm.Active);
        Assert.False(harness.Window.FindControl<ItemsControl>("LeftTabStrip")!.IsVisible);

        await vm.MoveTabAcrossAsync(tabs[0], vm.RightTabs, 0);
        Assert.Equal([tabs[0]], vm.LeftTabs.Tabs);
        Assert.Equal(3, vm.RightTabs.Tabs.Count);
    });

    /// <summary>The folder (on screen), alpha and beta on the left; one tab on the right.</summary>
    private async Task<WindowHarness> ThreeTabsAsync()
    {
        VfsPath alpha = VfsPath.Local(Path.Combine(_folder, "alpha"));
        var harness = new WindowHarness(Local(), new StartupTabs(new SideStart([Folder, alpha, Beta], 0, Folder, null), StartupTabs.Single(Folder).Right));
        await harness.ShowAsync();
        await harness.ViewModel.Left.Completed;
        Settle(harness);
        return harness;
    }

    private static Button TabButton(WindowHarness harness, PanelViewModel tab) => harness.Window.GetVisualDescendants().OfType<Button>()
        .Single(button => button.Classes.Contains("tab") && ReferenceEquals(button.DataContext, tab));

    private static ContentPresenter Container(WindowHarness harness, PanelViewModel tab) => TabButton(harness, tab).FindAncestorOfType<ContentPresenter>()!;

    /// <summary>A point of the tab, <paramref name="across"/> of its width from its start.</summary>
    private static Point At(WindowHarness harness, PanelViewModel tab, double across)
    {
        Button button = TabButton(harness, tab);
        return button.TranslatePoint(new Point(button.Bounds.Width * across, button.Bounds.Height / 2), harness.Window)!.Value;
    }

    private static Point Free(WindowHarness harness, string name)
    {
        ItemsControl strip = harness.Window.FindControl<ItemsControl>(name)!;
        return strip.TranslatePoint(new Point(strip.Bounds.Width - 10, strip.Bounds.Height / 2), harness.Window)!.Value;
    }

    private static void Click(WindowHarness harness, Point at)
    {
        harness.Window.MouseDown(at, MouseButton.Left);
        harness.Window.MouseUp(at, MouseButton.Left);
    }

    private static void Drag(WindowHarness harness, Point from, Point to)
    {
        harness.Window.MouseDown(from, MouseButton.Left);
        harness.Window.MouseMove(new Point(from.X + 10, from.Y));
        harness.Window.MouseMove(to);
        harness.Window.MouseUp(to, MouseButton.Left);
        Settle(harness);
    }

    private static void Settle(WindowHarness harness)
    {
        Dispatcher.UIThread.RunJobs();
        harness.Window.UpdateLayout();
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Cmd on macOS, Ctrl elsewhere; the window takes either.</summary>
    private static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static LocalFileSystemProvider Local() => new(DirectoryReaders.ForCurrentOs());

    private static async Task PressAsync(WindowHarness harness, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        harness.Window.KeyPressQwerty(key, modifiers);
        harness.Window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        await Task.Yield();
        Dispatcher.UIThread.RunJobs();
    }
}
