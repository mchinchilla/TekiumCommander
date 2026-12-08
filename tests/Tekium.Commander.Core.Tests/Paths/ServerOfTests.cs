using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Connections;
using Tekium.Commander.Core.Paths;
using Xunit;

namespace Tekium.Commander.Core.Tests.Paths;

/// <summary>The server a location lives on, for what disconnecting it must move away (docs/adr/0055).</summary>
public sealed class ServerOfTests
{
    private static VfsAuthority Authority(string host)
    {
        Assert.True(VfsAuthority.TryCreate("ana", host, 22, out VfsAuthority? authority));
        return authority;
    }

    [Fact]
    public void AFolderOnAServerIsOnIt() =>
        Assert.Equal(new RemoteServer("sftp", Authority("web")), VfsPaths.ServerOf(new VfsPath("sftp", "/srv") { Authority = Authority("web") }));

    [Fact]
    public void AnArchiveOnAServerIsOnThatServer()
    {
        var archive = new VfsPath("sftp", "/srv/backup.zip") { Authority = Authority("web") };

        Assert.Equal(new RemoteServer("sftp", Authority("web")), VfsPaths.ServerOf(VfsPath.Inside(archive, "zip") with { Path = "/docs" }));
    }

    [Fact]
    public void LocalFoldersAndLocalArchivesAreOnNoServer()
    {
        Assert.Null(VfsPaths.ServerOf(VfsPath.Local("/home/ana")));
        Assert.Null(VfsPaths.ServerOf(VfsPath.Inside(VfsPath.Local("/home/ana/a.zip"), "zip")));
    }
}
