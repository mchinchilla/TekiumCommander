using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// The connections window (docs/adr/0052): Ctrl+F (Cmd+F) or the toolbar opens it, Save keeps a server in settings
/// without a password, and Connect opens it in the active panel as its typed address would.
/// </summary>
public sealed class ConnectionsWindowTests
{
    private const string Scheme = "rmt";

    [Fact]
    public Task CtrlFOpensItWithTheLoadedProtocolAndEscClosesIt() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();

        ConnectionsWindow window = await session.OpenWindowAsync();
        var connections = Assert.IsType<ConnectionsViewModel>(window.DataContext);
        Assert.Equal([Scheme], connections.Schemes);
        Assert.Equal("2200", connections.PortHint);
        Assert.Empty(connections.Saved);
        Snapshots.Save(window, "connections-empty");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => session.Harness.Window.OwnedWindows.Count == 0);
    });

    [Fact]
    public Task SaveKeepsTheServerAndConnectOpensItInTheActivePanel() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();
        ConnectionsWindow window = await session.OpenWindowAsync();
        var connections = Assert.IsType<ConnectionsViewModel>(window.DataContext);

        connections.Name = "Web";
        connections.Host = "Web.Example.org";
        connections.User = "deploy";
        connections.Folder = "var/www";
        connections.SaveCommand.Execute(null);

        SavedConnection saved = Assert.Single(session.Harness.ViewModel.Settings.Connections);
        Assert.Equal("Web", saved.Name);
        Assert.Equal("rmt://deploy@web.example.org:2200/var/www", Core.Paths.VfsPaths.Display(saved.Location));
        Assert.Same(connections.Saved[0], connections.Selected);
        Snapshots.Save(window, "connections-saved");

        session.Remote.Answer(new Listed(Listings.With(saved.Location, "index.html")));
        connections.ConnectCommand.Execute(null);
        await WindowHarness.Until(() => session.Harness.Window.OwnedWindows.Count == 0);
        await WindowHarness.Until(() => session.Harness.ViewModel.Active.Path == saved.Location);
        Assert.Equal(saved.Location, Assert.Single(session.Remote.Requests));
    });

    [Fact]
    public Task ABadFormSaysWhyAndGoesNowhere() => UiThread.Run(async () =>
    {
        using Session session = await Session.OpenAsync();
        ConnectionsWindow window = await session.OpenWindowAsync();
        var connections = Assert.IsType<ConnectionsViewModel>(window.DataContext);

        connections.ConnectCommand.Execute(null);
        Assert.Equal(session.Harness.ViewModel.Strings.ConnectionsProblemHost, connections.Problem);

        connections.Host = "h";
        connections.Port = "99999";
        connections.ConnectCommand.Execute(null);
        Assert.Equal(session.Harness.ViewModel.Strings.ConnectionsProblemPort, connections.Problem);

        connections.Port = string.Empty;
        connections.SaveCommand.Execute(null);   // no name
        Assert.Equal(session.Harness.ViewModel.Strings.ConnectionsProblemName, connections.Problem);
        Assert.Empty(session.Harness.ViewModel.Settings.Connections);
        Snapshots.Save(window, "connections-problem");

        Assert.Single(session.Harness.Window.OwnedWindows);
        Assert.Empty(session.Remote.Requests);
        window.Close();
    });

    [Fact]
    public Task ASavedServerFillsTheFormAndCanBeChangedOrDeleted() => UiThread.Run(async () =>
    {
        Assert.True(VfsAuthority.TryCreate("ana", "nas.local", 2200, out VfsAuthority? nas));
        Assert.True(VfsAuthority.TryCreate("bo", "web", 2222, out VfsAuthority? web));
        AppSettings settings = AppSettings.Default with
        {
            Connections = [new("NAS", new VfsPath(Scheme, "/") { Authority = nas }), new("Web", new VfsPath(Scheme, "/srv") { Authority = web })],
        };
        using Session session = await Session.OpenAsync(settings);
        ConnectionsWindow window = await session.OpenWindowAsync();
        var connections = Assert.IsType<ConnectionsViewModel>(window.DataContext);

        // Opens on the first; the defaults show as empty fields.
        Assert.Equal("NAS", connections.Name);
        Assert.Equal(string.Empty, connections.Port);
        connections.Selected = connections.Saved[1];
        Assert.Equal(("Web", "web", "2222", "bo", "/srv"), (connections.Name, connections.Host, connections.Port, connections.User, connections.Folder));

        connections.Folder = "/srv/www";
        connections.SaveCommand.Execute(null);
        Assert.Equal("/srv/www", session.Harness.ViewModel.Settings.Connections[1].Location.Path);
        Assert.Equal(2, connections.Saved.Count);

        connections.Selected = connections.Saved[0];
        connections.DeleteCommand.Execute(null);
        Assert.Equal("Web", Assert.Single(session.Harness.ViewModel.Settings.Connections).Name);
        Assert.Null(connections.Selected);
        Assert.Equal(string.Empty, connections.Host);
        window.Close();
    });

    [Fact]
    public Task ServersAModuleOffersAreListedAndCanBeSavedAsTheUsersOwn() => UiThread.Run(async () =>
    {
        Assert.True(VfsAuthority.TryCreate("deploy", "web.example.org", 2222, out VfsAuthority? web));
        Assert.True(VfsAuthority.TryCreate("ana", "nas", 2200, out VfsAuthority? nas));
        var offered = new FixedConnectionSource("~/.ssh/config", new ConnectionsListed(new OfferedConnection[]
        {
            new("web", new VfsPath(Scheme, "/") { Authority = web }),
            new("local", VfsPath.Local(Listings.Here.Path)),                       // no server: not a connection
            new("elsewhere", new VfsPath("ftp", "/") { Authority = nas }),         // a scheme nobody loaded
            new("  ", new VfsPath(Scheme, "/") { Authority = nas }),               // no name
            new("nas", new VfsPath(Scheme, "/") { Authority = nas }),
        }));
        var broken = new FixedConnectionSource("/etc/servers", new ConnectionsUnreadable());
        using Session session = await Session.OpenAsync(sources: [offered, broken]);
        ConnectionsWindow window = await session.OpenWindowAsync();
        var connections = Assert.IsType<ConnectionsViewModel>(window.DataContext);
        await WindowHarness.Until(() => window.OfferedLoaded);

        Assert.Equal(["web", "nas"], connections.Offered.Select(item => item.Name));
        Assert.Equal(session.Harness.ViewModel.Strings.ConnectionsFrom("~/.ssh/config"), connections.OfferedHeading);
        Assert.Equal(session.Harness.ViewModel.Strings.ConnectionsUnreadable("/etc/servers"), connections.OfferedProblem);
        Snapshots.Save(window, "connections-offered");

        connections.SelectedOffered = connections.Offered[0];
        Assert.Null(connections.Selected);
        Assert.Equal(("web", "web.example.org", "2222", "deploy"), (connections.Name, connections.Host, connections.Port, connections.User));

        connections.SaveCommand.Execute(null);
        Assert.Equal("web", Assert.Single(session.Harness.ViewModel.Settings.Connections).Name);
        Assert.Null(connections.SelectedOffered);
        Assert.Equal(2, connections.Offered.Count);   // offered stays offered
        window.Close();
    });

    [Fact]
    public Task WithNoRemoteFileSystemThereIsNothingToConnectTo() => UiThread.Run(async () =>
    {
        var local = new ScriptedProvider();
        local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        using var harness = new WindowHarness(local, Listings.Here);
        await harness.ShowAsync();
        await harness.ViewModel.Left.Completed;

        harness.Window.KeyPressQwerty(PhysicalKey.F, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<ConnectionsWindow>().Any());
        ConnectionsWindow window = harness.Window.OwnedWindows.OfType<ConnectionsWindow>().Single();
        var connections = Assert.IsType<ConnectionsViewModel>(window.DataContext);

        Assert.False(connections.CanConnect);
        Snapshots.Save(window, "connections-unavailable");
        window.Close();
    });

    private sealed class Session : IDisposable
    {
        private Session(WindowHarness harness, ScriptedProvider remote)
        {
            Harness = harness;
            Remote = remote;
        }

        public WindowHarness Harness { get; }

        public ScriptedProvider Remote { get; }

        public static async Task<Session> OpenAsync(AppSettings? settings = null, IConnectionSource[]? sources = null)
        {
            var local = new ScriptedProvider();
            local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
            local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        local.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
            var remote = new ScriptedProvider(Scheme);
            var harness = new WindowHarness(local, Listings.Here, settings, modules: new RemoteModule(remote, 2200, sources ?? []));
            await harness.ShowAsync();
            await harness.ViewModel.Left.Completed;
            return new Session(harness, remote);
        }

        public async Task<ConnectionsWindow> OpenWindowAsync()
        {
            Harness.Window.KeyPressQwerty(PhysicalKey.F, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
            await WindowHarness.Until(() => Harness.Window.OwnedWindows.OfType<ConnectionsWindow>().Any(w => w.IsVisible));
            Dispatcher.UIThread.RunJobs();
            return Harness.Window.OwnedWindows.OfType<ConnectionsWindow>().Single();
        }

        public void Dispose() => Harness.Dispose();
    }
}
