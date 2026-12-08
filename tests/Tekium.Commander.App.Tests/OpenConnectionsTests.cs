using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// The servers in use (docs/adr/0055): the button over the panels shows only while there is one; disconnecting moves
/// the panels on that server home first, then has the module end the session. The connections window marks the saved
/// servers in use and disconnects them too.
/// </summary>
public sealed class OpenConnectionsTests
{
    private const string Scheme = "rmt";

    private static readonly VfsPath Home = VfsPath.Local(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    private static VfsAuthority Server(string host)
    {
        Assert.True(VfsAuthority.TryCreate("ana", host, 2200, out VfsAuthority? authority));
        return authority;
    }

    [Fact]
    public Task APanelOnAServerShowsTheButtonAndDisconnectingTakesItHomeBeforeEndingTheSession() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();
        MainWindowViewModel vm = session.Harness.ViewModel;
        Control button = session.Harness.Window.FindControl<Control>("OpenConnectionsButton")!;
        Assert.False(vm.OpenConnections.HasAny);
        Assert.False(button.IsVisible);

        // A password still to give: no session yet, but the panel is there.
        VfsPath remote = new(Scheme, "/srv") { Authority = Server("web") };
        session.Remote.Answer(new Listed(Listings.With(remote, "index.html")));
        await vm.Left.LoadAsync(remote);
        OpenConnection item = Assert.Single(vm.OpenConnections.Items);
        Assert.Equal(vm.Strings.OpenConnectionsIdle, item.State);
        Assert.Equal("rmt://ana@web:2200", item.Address);
        Assert.True(button.IsVisible);
        Assert.Equal("1", vm.OpenConnections.CountText);

        // The module says it is connected, from its own thread.
        await Task.Run(() => session.Sessions.Add(new RemoteSession(Server("web"), IsConnected: true)));
        await WindowHarness.Until(() => vm.OpenConnections.Items is [{ IsConnected: true }]);
        Assert.Equal(vm.Strings.OpenConnectionsConnected, vm.OpenConnections.Items[0].State);
        Snapshots.Save(session.Harness.Window, "open-connections-button");

        session.Local.Answer(new Listed(Listings.With(Home, "a.txt")));
        await vm.OpenConnections.DisconnectCommand.ExecuteAsync(vm.OpenConnections.Items[0]);

        Assert.Equal(Home, vm.Left.Path);
        Assert.Equal([Server("web")], session.Sessions.Disconnected);
        Assert.Equal([Home], session.Sessions.PanelsWhenDisconnected);   // left first: nothing connected again
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.OpenConnections.HasAny);
        Assert.False(button.IsVisible);
    });

    [Fact]
    public Task ATabNotOnScreenOnTheServerGoesHomeToo() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();
        MainWindowViewModel vm = session.Harness.ViewModel;
        PanelViewModel first = vm.Left;
        VfsPath remote = new(Scheme, "/srv") { Authority = Server("web") };
        session.Local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        await vm.NewTabAsync();
        PanelViewModel away = vm.Left;
        session.Remote.Answer(new Listed(Listings.With(remote, "index.html")));
        await away.LoadAsync(remote);
        session.Local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        await vm.SelectTabAsync(first);
        session.Local.Answer(new Listed(Listings.With(Home, "a.txt")));

        await vm.OpenConnections.DisconnectAsync(new Core.Connections.RemoteServer(Scheme, Server("web")));

        Assert.Equal(Home, away.Path);
        Assert.Same(first, vm.Left);   // the tab on screen stays where it was
        Assert.Equal([Server("web")], session.Sessions.Disconnected);
        Assert.False(vm.OpenConnections.HasAny);
    });

    [Fact]
    public Task TheConnectionsWindowMarksASavedServerInUseAndDisconnectsIt() => UiThread.Run(async () =>
    {
        VfsPath saved = new(Scheme, "/") { Authority = Server("nas") };
        AppSettings settings = AppSettings.Default with { Connections = [new("NAS", saved), new("Web", new VfsPath(Scheme, "/") { Authority = Server("web") })] };
        using Session session = await Session.OpenAsync(settings);
        MainWindowViewModel vm = session.Harness.ViewModel;
        session.Sessions.Add(new RemoteSession(Server("nas"), IsConnected: true));
        await WindowHarness.Until(() => vm.OpenConnections.HasAny);
        Assert.Equal("NAS", vm.OpenConnections.Items[0].Title);   // the saved name, not only the address

        session.Harness.Window.KeyPressQwerty(Avalonia.Input.PhysicalKey.F, OperatingSystem.IsMacOS() ? Avalonia.Input.RawInputModifiers.Meta : Avalonia.Input.RawInputModifiers.Control);
        await WindowHarness.Until(() => session.Harness.Window.OwnedWindows.OfType<ConnectionsWindow>().Any(w => w.IsVisible));
        ConnectionsWindow window = session.Harness.Window.OwnedWindows.OfType<ConnectionsWindow>().Single();
        var connections = Assert.IsType<ConnectionsViewModel>(window.DataContext);

        Assert.Equal(vm.Strings.OpenConnectionsConnected, connections.Saved[0].State);
        Assert.Null(connections.Saved[1].State);
        Assert.True(connections.CanDisconnect);            // NAS is selected on opening
        Snapshots.Save(window, "connections-in-use");
        connections.Selected = connections.Saved[1];
        Assert.False(connections.CanDisconnect);

        connections.Selected = connections.Saved[0];
        await connections.DisconnectCommand.ExecuteAsync(null);

        Assert.Equal([Server("nas")], session.Sessions.Disconnected);
        await WindowHarness.Until(() => connections.Saved[0].State is null);
        Assert.False(connections.CanDisconnect);
        window.Close();
    });

    [Fact]
    public Task ATabsCloseButtonClosesItWithoutShowingIt() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();
        MainWindowViewModel vm = session.Harness.ViewModel;
        PanelViewModel first = vm.Left;
        session.Local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        await vm.NewTabAsync();
        Assert.Equal(2, vm.LeftTabs.Tabs.Count);
        PanelViewModel second = vm.Left;
        Dispatcher.UIThread.RunJobs();
        session.Harness.Window.UpdateLayout();
        Snapshots.Save(session.Harness.Window, "tabs-close-button");

        // A real click on the × of the tab not on screen: it closes, and the tab on screen stays.
        Button close = session.Harness.Window.FindControl<ItemsControl>("LeftTabStrip")!.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Classes.Contains("tabclose") && ReferenceEquals(b.DataContext, first));
        Assert.Equal(vm.CloseTabTip, ToolTip.GetTip(close));
        Avalonia.Point center = close.TranslatePoint(new Avalonia.Point(close.Bounds.Width / 2, close.Bounds.Height / 2), session.Harness.Window)!.Value;
        session.Harness.Window.MouseDown(center, Avalonia.Input.MouseButton.Left);
        session.Harness.Window.MouseUp(center, Avalonia.Input.MouseButton.Left);
        await WindowHarness.Until(() => vm.LeftTabs.Tabs.Count == 1);

        Assert.Same(second, Assert.Single(vm.LeftTabs.Tabs));
        Assert.Same(second, vm.Left);
    });

    [Fact]
    public Task TheButtonsListOpensAndItsDisconnectButtonWorks() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();
        MainWindowViewModel vm = session.Harness.ViewModel;
        VfsPath remote = new(Scheme, "/srv") { Authority = Server("web") };
        session.Remote.Answer(new Listed(Listings.With(remote, "index.html")));
        await vm.Left.LoadAsync(remote);
        session.Sessions.Add(new RemoteSession(Server("web"), IsConnected: true));
        await WindowHarness.Until(() => vm.OpenConnections.Items is [{ IsConnected: true }]);
        Dispatcher.UIThread.RunJobs();
        session.Harness.Window.UpdateLayout();

        // Opened with a real click, as the user would.
        var dropDown = session.Harness.Window.FindControl<DropDownButton>("OpenConnectionsButton")!;
        Avalonia.Point center = dropDown.TranslatePoint(new Avalonia.Point(dropDown.Bounds.Width / 2, dropDown.Bounds.Height / 2), session.Harness.Window)!.Value;
        session.Harness.Window.MouseDown(center, Avalonia.Input.MouseButton.Left);
        session.Harness.Window.MouseUp(center, Avalonia.Input.MouseButton.Left);
        var list = (StackPanel)((Flyout)dropDown.Flyout!).Content!;
        await WindowHarness.Until(() => list.IsEffectivelyVisible && list.GetVisualDescendants().OfType<Button>().Any());
        Dispatcher.UIThread.RunJobs();
        Snapshots.Save(session.Harness.Window, "open-connections-list");

        Button disconnect = list.GetVisualDescendants().OfType<Button>().Single();
        Assert.Equal(vm.Strings.OpenConnectionsDisconnect, disconnect.Content);
        Assert.True(disconnect.IsEffectivelyEnabled);
        Assert.Same(vm.OpenConnections.Items[0], disconnect.CommandParameter);
        Assert.Single(list.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "rmt://ana@web:2200" && t.IsEffectivelyVisible);

        session.Local.Answer(new Listed(Listings.With(Home, "a.txt")));
        disconnect.Command!.Execute(disconnect.CommandParameter);
        await WindowHarness.Until(() => session.Sessions.Disconnected.Count == 1 && !vm.OpenConnections.HasAny);
        Assert.Equal(Home, vm.Left.Path);
    });

    /// <summary>Sessions a test opens by hand, recording where the panels were when it was told to disconnect.</summary>
    private sealed class FakeSessions(Func<VfsPath> panel) : IRemoteSessions
    {
        private readonly Lock _lock = new();
        private readonly List<RemoteSession> _open = [];

        public string Scheme => OpenConnectionsTests.Scheme;

        public IReadOnlyList<RemoteSession> Open
        {
            get
            {
                lock (_lock)
                {
                    return [.. _open];
                }
            }
        }

        public List<VfsAuthority> Disconnected { get; } = [];

        public List<VfsPath> PanelsWhenDisconnected { get; } = [];

        public event EventHandler? Changed;

        public void Add(RemoteSession session)
        {
            lock (_lock)
            {
                _open.Add(session);
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        public ValueTask DisconnectAsync(VfsAuthority authority, CancellationToken cancellationToken)
        {
            Disconnected.Add(authority);
            PanelsWhenDisconnected.Add(panel());
            lock (_lock)
            {
                _open.RemoveAll(session => session.Authority == authority);
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SessionsModule(IFileSystemProvider provider, IRemoteSessions sessions) : ITekiumModule
    {
        public string Id => "test.remote";

        public void Register(IModuleRegistry registry)
        {
            registry.AddFileSystem(provider);
            registry.AddRemoteScheme(new RemoteScheme(provider.Scheme, 2200));
            registry.AddRemoteSessions(sessions);
        }
    }

    private sealed class Session : IDisposable
    {
        private Session(WindowHarness harness, ScriptedProvider local, ScriptedProvider remote, FakeSessions sessions)
        {
            Harness = harness;
            Local = local;
            Remote = remote;
            Sessions = sessions;
        }

        public WindowHarness Harness { get; }

        public ScriptedProvider Local { get; }

        public ScriptedProvider Remote { get; }

        public FakeSessions Sessions { get; }

        public static async Task<Session> OpenAsync(AppSettings? settings = null)
        {
            var local = new ScriptedProvider();
            local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
            local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
            var remote = new ScriptedProvider(Scheme);
            WindowHarness? harness = null;
            var sessions = new FakeSessions(() => harness!.ViewModel.Left.Path);
            harness = new WindowHarness(local, Listings.Here, settings, modules: new SessionsModule(remote, sessions));
            await harness.ShowAsync();
            await harness.ViewModel.Left.Completed;
            return new Session(harness, local, remote, sessions);
        }

        public void Dispose() => Harness.Dispose();
    }
}
