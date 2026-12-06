using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>Saved connections in settings.json (docs/adr/0052): a name and a server location, never a password.</summary>
public sealed class ConnectionsSettingsCodecTests
{
    [Fact]
    public void NothingSavedIsNoConnections() => Assert.Empty(Read("{}").Connections);

    [Fact]
    public void WhatIsWrittenReadsBackInOrder()
    {
        var connections = new SavedConnection[] { new("Web", Server("deploy", "web.example.org", 2222, "/var/www")), new("Home", Server("ana", "nas.local", 22, "/")) };

        AppSettings read = Read(SettingsCodec.Write(AppSettings.Default with { Connections = connections }));

        Assert.Equal(connections, read.Connections);
    }

    [Fact]
    public void TheSameConnectionsAreEqualWhateverListHoldsThem()
    {
        SavedConnection web = new("Web", Server("deploy", "web.example.org", 22, "/"));

        Assert.Equal(AppSettings.Default with { Connections = [web] }, AppSettings.Default with { Connections = new List<SavedConnection> { web } });
        Assert.NotEqual(AppSettings.Default with { Connections = [web] }, AppSettings.Default);
    }

    [Fact]
    public void NothingButTheNameAndTheLocationIsWritten()
    {
        string json = SettingsCodec.Write(AppSettings.Default with { Connections = [new("Web", Server("deploy", "web.example.org", 22, "/srv"))] });

        Assert.Contains("\"connections\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ABadEntryCostsOnlyItself()
    {
        const string json = """
            { "connections": [
                { "name": "Good", "location": { "scheme": "sftp", "path": "/srv", "user": "ana", "host": "a.example.org", "port": 22 } },
                { "name": "", "location": { "scheme": "sftp", "path": "/", "user": "ana", "host": "b", "port": 22 } },
                { "location": { "scheme": "sftp", "path": "/", "user": "ana", "host": "c", "port": 22 } },
                { "name": "No server", "location": { "scheme": "mem", "path": "/a" } },
                { "name": "Bad host", "location": { "scheme": "sftp", "path": "/", "user": "ana", "host": "bad host", "port": 22 } },
                { "name": "Relative", "location": { "scheme": "sftp", "path": "srv", "user": "ana", "host": "d", "port": 22 } },
                { "name": "In an archive", "location": { "scheme": "zip", "path": "/", "archive": { "scheme": "sftp", "path": "/a.zip", "user": "ana", "host": "e", "port": 22 } } },
                42,
                { "name": "Also good", "location": { "scheme": "sftp", "path": "/", "user": "bo", "host": "f", "port": 2200 } }
            ] }
            """;

        IReadOnlyList<SavedConnection> read = Read(json).Connections;

        Assert.Equal(["Good", "Also good"], read.Select(connection => connection.Name));
        Assert.Equal(Server("ana", "a.example.org", 22, "/srv"), read[0].Location);
    }

    [Theory]
    [InlineData("""{ "connections": 3 }""")]
    [InlineData("""{ "connections": { "name": "x" } }""")]
    public void ConnectionsOfTheWrongShapeAreNoneAndTheRestStays(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        AppSettings read = Read(json.Insert(1, """ "showHidden": true, """));

        Assert.Empty(read.Connections);
        Assert.True(read.ShowHidden);
    }

    [Fact]
    public void ALongNameIsCut()
    {
        string name = new('n', ConnectionsCodec.MaxNameLength + 10);

        string json = SettingsCodec.Write(AppSettings.Default with { Connections = [new(name, Server("ana", "h", 22, "/"))] });

        Assert.Equal(ConnectionsCodec.MaxNameLength, Read(json).Connections[0].Name.Length);
    }

    [Fact]
    public void ConnectionsBeyondTheLimitAreDropped()
    {
        var many = new SavedConnection[ConnectionsCodec.MaxConnections + 5];
        for (int i = 0; i < many.Length; i++)
        {
            many[i] = new SavedConnection("c" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), Server("ana", "h", 22, "/"));
        }

        Assert.Equal(ConnectionsCodec.MaxConnections, Read(SettingsCodec.Write(AppSettings.Default with { Connections = many })).Connections.Count);
    }

    private static VfsPath Server(string user, string host, int port, string path)
    {
        Assert.True(VfsAuthority.TryCreate(user, host, port, out VfsAuthority? authority));
        return new VfsPath("sftp", path) { Authority = authority };
    }

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}
