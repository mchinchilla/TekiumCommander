using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Connections;
using Xunit;

namespace Tekium.Commander.Core.Tests.Connections;

/// <summary>The connections window's fields to a location (docs/adr/0052): the same rules as a typed address.</summary>
public sealed class ConnectionAddressTests
{
    [Fact]
    public void EveryFieldGivenIsTheLocation()
    {
        VfsPath location = Built(new ConnectionFields("sftp", "Web.Example.org", "2222", "deploy", "/var/www"));

        Assert.Equal("sftp", location.Scheme);
        Assert.Equal("/var/www", location.Path);
        Assert.Equal("deploy", location.Authority?.User);
        Assert.Equal("web.example.org", location.Authority?.Host);
        Assert.Equal(2222, location.Authority?.Port);
    }

    [Fact]
    public void EmptyPortUserAndFolderTakeTheDefaults()
    {
        VfsPath location = Built(new ConnectionFields("sftp", "nas.local", " ", "", ""));

        Assert.Equal("/", location.Path);
        Assert.Equal("ana", location.Authority?.User);
        Assert.Equal(22, location.Authority?.Port);
    }

    [Theory]
    [InlineData("srv/data", "/srv/data")]
    [InlineData("  /srv  ", "/srv")]
    public void AFolderIsFromTheRoot(string folder, string expected) =>
        Assert.Equal(expected, Built(new ConnectionFields("sftp", "h", "", "", folder)).Path);

    [Fact]
    public void AnIpv6AddressMayCarryItsBrackets() =>
        Assert.Equal("fe80::1", Built(new ConnectionFields("sftp", "[fe80::1]", "", "", "")).Authority?.Host);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AServerIsNeeded(string host) =>
        Assert.Equal(ConnectionProblem.NoHost, Problem(new ConnectionFields("sftp", host, "", "", "")));

    [Theory]
    [InlineData("bad host")]
    [InlineData("ana@host")]
    [InlineData("host/x")]
    public void TheServerIsChecked(string host) =>
        Assert.Equal(ConnectionProblem.BadHost, Problem(new ConnectionFields("sftp", host, "", "", "")));

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("22a")]
    [InlineData("-1")]
    public void ThePortIsANumberFrom1To65535(string port) =>
        Assert.Equal(ConnectionProblem.BadPort, Problem(new ConnectionFields("sftp", "h", port, "", "")));

    [Theory]
    [InlineData("ana:secret")]
    [InlineData("a/b")]
    public void AUserWithAPasswordOrASlashIsRefused(string user) =>
        Assert.Equal(ConnectionProblem.BadUser, Problem(new ConnectionFields("sftp", "h", "", user, "")));

    [Fact]
    public void ASchemeThatIsNotRemoteIsRefused() =>
        Assert.Equal(ConnectionProblem.UnknownScheme, Problem(new ConnectionFields("zip", "h", "", "", "")));

    [Fact]
    public void ALocationGivesBackItsFields()
    {
        var fields = new ConnectionFields("sftp", "web.example.org", "2222", "deploy", "/var/www");

        Assert.Equal(fields, ConnectionAddress.FieldsOf(Built(fields)));
    }

    private static VfsPath Built(ConnectionFields fields) =>
        Assert.IsType<ConnectionBuilt>(ConnectionAddress.Build(fields, "ana", new Schemes()).Value).Location;

    private static ConnectionProblem Problem(ConnectionFields fields) =>
        Assert.IsType<ConnectionInvalid>(ConnectionAddress.Build(fields, "ana", new Schemes()).Value).Problem;

    private sealed class Schemes : Tekium.Commander.Core.Paths.IRemoteSchemes
    {
        public bool TryGetDefaultPort(string scheme, out int port)
        {
            port = 22;
            return scheme == "sftp";
        }
    }
}
