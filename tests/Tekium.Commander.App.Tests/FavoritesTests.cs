using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// The favorites (docs/adr/0056): a thin bar over the panels when chosen, a menu on Ctrl/⌘+D either way. A click opens
/// one in the active panel, a middle click in a new tab; dragging a chip reorders; what does not fit goes to ».
/// </summary>
public sealed class FavoritesTests
{
    private static readonly VfsPath Docs = VfsPath.Local(Listings.Under("docs"));
    private static readonly VfsPath Music = VfsPath.Local(Listings.Under("music"));
    private static readonly VfsPath Photos = VfsPath.Local(Listings.Under("photos"));

    private static AppSettings WithBar(params VfsPath[] places)
    {
        var favorites = new SavedFavorite[places.Length];
        for (int i = 0; i < places.Length; i++)
        {
            favorites[i] = new SavedFavorite(Core.Favorites.FavoriteList.NameOf(places[i]), places[i]);
        }

        return AppSettings.Default with { Favorites = favorites, FavoritesBar = true };
    }

    [Fact]
    public Task TheBarIsOffByDefaultAndSettingsTurnsItOn() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();
        Control bar = session.Window.FindControl<Control>("FavoritesBar")!;
        Assert.False(bar.IsVisible);

        session.ViewModel.Settings.FavoritesBar = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(bar.IsVisible);
        // Empty, it says how to add one; the key as typed, never translated.
        Assert.Contains(OperatingSystem.IsMacOS() ? "⌘D" : "Ctrl+D", session.ViewModel.FavoritesHint, StringComparison.Ordinal);
        Assert.True(session.ViewModel.Favorites.BarVisible);
    });

    [Fact]
    public Task AClickOnAChipOpensItInTheActivePanelAndAMiddleClickInANewTab() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync(WithBar(Docs, Music));
        MainWindowViewModel vm = session.ViewModel;
        Snapshots.Save(session.Window, "favorites-bar");

        session.Local.Answer(new Listed(Listings.With(Docs, "report.pdf")));
        Click(Chip(session, "docs"), MouseButton.Left);
        await WindowHarness.Until(() => vm.Left.Path == Docs);
        await vm.Left.Completed;

        session.Local.Answer(new Listed(Listings.With(Music, "song.flac")));
        Click(Chip(session, "music"), MouseButton.Middle);
        await WindowHarness.Until(() => vm.LeftTabs.Tabs.Count == 2 && vm.Left.Path == Music);
        Assert.Equal(Docs, vm.LeftTabs.Tabs[0].Path);   // the panel it was in stays where it was
    });

    [Fact]
    public Task CtrlDOpensTheMenuWithoutTheBarAndKeepsTheCurrentFolder() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync(AppSettings.Default with { Favorites = [new SavedFavorite("docs", Docs)] });
        MainWindowViewModel vm = session.ViewModel;
        Assert.False(session.Window.FindControl<Control>("FavoritesBar")!.IsVisible);

        session.Window.KeyPressQwerty(PhysicalKey.D, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        ContextMenu menu = await OpenMenu(session);
        Snapshots.Save(session.Window, "favorites-menu");
        MenuItem[] items = [.. ((IEnumerable<Control>)menu.ItemsSource!).OfType<MenuItem>()];
        Assert.Equal([vm.Strings.FavoritesAdd, "docs", vm.Strings.FavoritesBarShow], items.Select(item => item.Header));

        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        Assert.Equal([Docs, Listings.Here], vm.Settings.Favorites.Select(favorite => favorite.Location));
        Assert.True(vm.Favorites.Contains(Listings.Here));
    });

    [Fact]
    public Task TheMenuOpensAFavoriteAndItsAddIsOffWhereTheFolderIsKept() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync(AppSettings.Default with { Favorites = [new SavedFavorite("here", Listings.Here), new SavedFavorite("docs", Docs)] });
        MainWindowViewModel vm = session.ViewModel;

        session.Window.KeyPressQwerty(PhysicalKey.D, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        MenuItem[] items = [.. ((IEnumerable<Control>)(await OpenMenu(session)).ItemsSource!).OfType<MenuItem>()];
        Assert.False(items[0].IsEnabled);

        session.Local.Answer(new Listed(Listings.With(Docs, "report.pdf")));
        items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await WindowHarness.Until(() => vm.Left.Path == Docs);
    });

    [Fact]
    public Task DraggingAChipPutsItWhereItIsDroppedAndOpensNothing() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync(WithBar(Docs, Music, Photos));
        MainWindowViewModel vm = session.ViewModel;
        Button docs = Chip(session, "docs");
        Button photos = Chip(session, "photos");
        Point from = Center(session, docs);
        Point to = photos.TranslatePoint(new Point(photos.Bounds.Width - 2, photos.Bounds.Height / 2), session.Window)!.Value;

        session.Window.MouseDown(from, MouseButton.Left);
        session.Window.MouseMove(new Point(from.X + 10, from.Y));
        session.Window.MouseMove(to);
        session.Window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["music", "photos", "docs"], vm.Settings.Favorites.Select(favorite => favorite.Name));
        Assert.Equal(Listings.Here, vm.Left.Path);   // a drop is not a click
    });

    [Fact]
    public Task AChipsMenuMovesAndRemovesIt() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync(WithBar(Docs, Music));
        MainWindowViewModel vm = session.ViewModel;

        Click(Chip(session, "music"), MouseButton.Right);
        MenuItem[] items = [.. ((IEnumerable<Control>)(await OpenMenu(session)).ItemsSource!).OfType<MenuItem>()];
        Assert.Equal(
            [vm.Strings.FavoritesRename, vm.Strings.FavoritesRelocate, vm.Strings.FavoritesMoveEarlier, vm.Strings.FavoritesMoveLater, vm.Strings.FavoritesRemove],
            items.Select(item => item.Header));
        Assert.False(items[3].IsEnabled);   // the last one goes no later
        items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["music", "docs"], vm.Settings.Favorites.Select(favorite => favorite.Name));

        session.Window.FavoritesMenu!.Close();
        Dispatcher.UIThread.RunJobs();
        Click(Chip(session, "docs"), MouseButton.Right);
        items = [.. ((IEnumerable<Control>)(await OpenMenu(session)).ItemsSource!).OfType<MenuItem>()];
        items[4].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["music"], vm.Settings.Favorites.Select(favorite => favorite.Name));
        Assert.Equal(Listings.Here, vm.Left.Path);
    });

    [Fact]
    public Task ARightClickOnTheBarsFreeSpaceOpensTheMenuOnceItHasChips() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync(WithBar(Docs));
        MainWindowViewModel vm = session.ViewModel;
        Button docs = Chip(session, "docs");
        Control bar = session.Window.FindControl<Control>("FavoritesBar")!;
        // Past the only chip, well short of »: free space, with the hint gone.
        Point free = docs.TranslatePoint(new Point(docs.Bounds.Width + 60, docs.Bounds.Height / 2), session.Window)!.Value;
        Assert.True(bar.TranslatePoint(new Point(bar.Bounds.Width / 2, 0), session.Window)!.Value.X > free.X);

        session.Window.MouseDown(free, MouseButton.Right);
        session.Window.MouseUp(free, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        MenuItem[] items = [.. ((IEnumerable<Control>)(await OpenMenu(session)).ItemsSource!).OfType<MenuItem>()];
        Assert.Equal(vm.Strings.FavoritesAdd, items[0].Header);
    });

    [Fact]
    public Task WhatDoesNotFitGoesToTheMoreButtonNeverToASecondLine() => UiThread.Run(async () =>
    {
        var many = new VfsPath[40];
        for (int i = 0; i < many.Length; i++)
        {
            many[i] = VfsPath.Local(Listings.Under("folder number " + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        using Session session = await Session.OpenAsync(WithBar(many));
        Dispatcher.UIThread.RunJobs();
        session.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Snapshots.Save(session.Window, "favorites-overflow");

        Button more = session.Window.FindControl<Button>("FavoritesMoreButton")!;
        Assert.True(more.IsVisible);
        Control bar = session.Window.FindControl<Control>("FavoritesBar")!;
        Assert.True(bar.Bounds.Height < 32, $"one line: {bar.Bounds.Height}");
        Button[] chips = [.. Chips(session)];
        Assert.Contains(chips, chip => chip.Bounds.Width == 0);
        Assert.All(chips.Where(chip => chip.Bounds.Width > 0), chip =>
            Assert.True(chip.TranslatePoint(new Point(chip.Bounds.Width, 0), more)!.Value.X <= 0, "a shown chip ends before »"));

        Click(more, MouseButton.Left);
        ContextMenu menu = await OpenMenu(session);
        Assert.Equal(many.Length + 2, ((IEnumerable<Control>)menu.ItemsSource!).OfType<MenuItem>().Count());
    });

    private static IEnumerable<Button> Chips(Session session) =>
        session.Window.FindControl<ItemsControl>("FavoritesStrip")!.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("favorite"));

    private static Button Chip(Session session, string name)
    {
        session.Window.UpdateLayout();
        return Chips(session).Single(b => b.DataContext is FavoriteItem item && item.Name == name);
    }

    private static Point Center(Session session, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), session.Window)!.Value;

    private static void Click(Control control, MouseButton button)
    {
        var window = (Window)TopLevel.GetTopLevel(control)!;
        Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, button);
        window.MouseUp(center, button);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<ContextMenu> OpenMenu(Session session)
    {
        await WindowHarness.Until(() => session.Window.FavoritesMenu is { IsOpen: true });
        Dispatcher.UIThread.RunJobs();
        return session.Window.FavoritesMenu!;
    }

    private sealed class Session : IDisposable
    {
        private Session(WindowHarness harness, ScriptedProvider local)
        {
            Harness = harness;
            Local = local;
        }

        public WindowHarness Harness { get; }

        public MainWindow Window => Harness.Window;

        public MainWindowViewModel ViewModel => Harness.ViewModel;

        public ScriptedProvider Local { get; }

        public static async Task<Session> OpenAsync(AppSettings? settings = null)
        {
            var local = new ScriptedProvider();
            local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
            local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
            var harness = new WindowHarness(local, Listings.Here, settings);
            await harness.ShowAsync();
            await harness.ViewModel.Left.Completed;
            Dispatcher.UIThread.RunJobs();
            harness.Window.UpdateLayout();
            return new Session(harness, local);
        }

        public void Dispose() => Harness.Dispose();
    }
}
