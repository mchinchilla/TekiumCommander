using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Core.Tests;

/// <summary>The sessions a module lists for the user to see and end (docs/adr/0055).</summary>
public sealed class RemoteSessionsCatalogTests
{
    [Fact]
    public void ASchemesSessionsAreFoundUntilItsModuleIsUnloaded()
    {
        var sessions = new FakeSessions("sftp");
        var catalog = new ModuleCatalog();
        var module = new FakeModule("tekium.sftp") { Sessions = [sessions] };

        catalog.Load(module);

        Assert.IsType<Registered>(Assert.Single(module.Results).Value);
        Assert.True(catalog.TryGetRemoteSessions("SFTP", out IRemoteSessions? found));
        Assert.Same(sessions, found);
        Assert.Same(sessions, Assert.Single(catalog.RemoteSessions).Sessions);

        catalog.Unload("tekium.sftp");

        Assert.False(catalog.TryGetRemoteSessions("sftp", out _));
        Assert.Empty(catalog.RemoteSessions);
    }

    [Fact]
    public void TheFirstSessionsOfASchemeWin()
    {
        var first = new FakeSessions("sftp");
        var catalog = new ModuleCatalog();
        var loser = new FakeModule("second") { Sessions = [new FakeSessions("sftp")] };

        catalog.Load(new FakeModule("first") { Sessions = [first] });
        catalog.Load(loser);

        Assert.Equal(new SchemeTaken("sftp", "first"), Assert.IsType<SchemeTaken>(Assert.Single(loser.Results).Value));
        Assert.True(catalog.TryGetRemoteSessions("sftp", out IRemoteSessions? found));
        Assert.Same(first, found);
    }

    [Fact]
    public void AChangeInAModulesSessionsIsPassedOnUntilItIsUnloaded()
    {
        var sessions = new FakeSessions("sftp");
        var catalog = new ModuleCatalog();
        int changes = 0;
        catalog.SessionsChanged += (_, _) => changes++;
        catalog.Load(new FakeModule("tekium.sftp") { Sessions = [sessions] });
        int afterLoad = changes;

        sessions.Add(new RemoteSession(Server("a"), IsConnected: true));
        Assert.Equal(afterLoad + 1, changes);

        catalog.Unload("tekium.sftp");
        int afterUnload = changes;
        Assert.True(afterUnload > afterLoad + 1);   // the list lost its sessions: said once more
        Assert.False(sessions.IsWatched);           // nothing of the host is left on the module's object

        sessions.Add(new RemoteSession(Server("b"), IsConnected: true));
        Assert.Equal(afterUnload, changes);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void SessionsWithoutASchemeAreABug(string? scheme) =>
        Assert.Throws<ArgumentException>(() => new ModuleCatalog().Load(new FakeModule("m") { Sessions = [new FakeSessions(scheme!)] }));

    private static VfsAuthority Server(string host) =>
        VfsAuthority.TryCreate("ana", host, 22, out VfsAuthority? authority) ? authority : throw new ArgumentException(host);
}
