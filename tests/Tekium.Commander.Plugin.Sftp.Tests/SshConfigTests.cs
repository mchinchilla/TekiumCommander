using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Plugin.Sftp.Config;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>
/// <c>~/.ssh/config</c> as OpenSSH reads it (docs/adr/0052). Every expectation below was first taken from
/// <c>ssh -G -F config host</c> on this same file; the user's own ~/.ssh is never read.
/// </summary>
public sealed class SshConfigTests : IDisposable
{
    private const string Config = """
        # comment
        Host web prod-*
            HostName %h.example.org
            User deploy
            IdentityFile ~/.ssh/web_key

        Host web
            Port 2222
            User other
            IdentityFile %d/.ssh/second

        host = nas "my box"
          hostname 192.168.1.10
          port=2200

        Host jump-target
          HostName 10.0.0.5
          ProxyJump bastion

        Match host nas
          User matched

        Host *.example.org !bad.example.org
          IdentitiesOnly yes

        Include conf.d/*.conf

        Host *
          User fallback
          IdentityFile ~/.ssh/id_all
        """;

    private readonly string _home = Directory.CreateTempSubdirectory("tekium-ssh-config-").FullName;

    private string Folder => Path.Combine(_home, ".ssh");

    public SshConfigTests()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "conf.d"));
        File.WriteAllText(Path.Combine(Folder, "config"), Config);
        File.WriteAllText(Path.Combine(Folder, "conf.d", "a.conf"), "Host included\n  HostName inc.example.org\n");
    }

    [Fact]
    public void FirstValueWinsAndIdentityFilesAddUp()
    {
        SshHostOptions web = Read().Resolve("web", 22);

        Assert.Equal(("web.example.org", "deploy", 2222), (web.HostName, web.User, web.Port));
        Assert.Equal([Key("web_key"), Key("second"), Key("id_all")], web.IdentityFiles);
        Assert.False(web.IdentitiesOnly);   // *.example.org is matched against "web", not its HostName
        Assert.False(web.NeedsProxy);
    }

    [Fact]
    public void AWildcardHostTakesItsNameIntoHostName()
    {
        SshHostOptions prod = Read().Resolve("prod-1", 22);

        Assert.Equal(("prod-1.example.org", "deploy", 22), (prod.HostName, prod.User, prod.Port));
        Assert.Equal([Key("web_key"), Key("id_all")], prod.IdentityFiles);
    }

    [Fact]
    public void KeyEqualsValueAndKeywordsInAnyCaseAndMatchBlocksApplyToNothing()
    {
        SshHostOptions nas = Read().Resolve("nas", 22);

        Assert.Equal(("192.168.1.10", "fallback", 2200), (nas.HostName, nas.User, nas.Port));
    }

    [Fact]
    public void ANegatedPatternRulesTheBlockOut()
    {
        SshConfig config = Read();

        Assert.True(config.Resolve("a.example.org", 22).IdentitiesOnly);
        Assert.False(config.Resolve("bad.example.org", 22).IdentitiesOnly);
    }

    [Fact]
    public void AProxiedHostIsMarked() => Assert.True(Read().Resolve("jump-target", 22).NeedsProxy);

    [Fact]
    public void AnIncludeUnderAHostBlockAppliesOnlyWhereThatBlockDoes()
    {
        // The Include sits under "Host *.example.org": its "Host included" never applies to "included" (ssh -G agrees).
        SshConfig config = Read();

        Assert.Equal("included", config.Resolve("included", 22).HostName);
        Assert.DoesNotContain("included", config.Aliases);
    }

    [Fact]
    public void AnIncludeAtTheTopIsRelativeToTheOpenSshFolder()
    {
        File.WriteAllText(Path.Combine(Folder, "config"), "Include conf.d/*.conf\nHost *\n  User fallback\n");

        SshConfig config = Read();

        Assert.Equal("inc.example.org", config.Resolve("included", 22).HostName);
        Assert.Equal(["included"], config.Aliases);
    }

    [Fact]
    public void AHashAfterTheValuesIsAComment()
    {
        File.WriteAllText(Path.Combine(Folder, "config"), "Host web # work\n  HostName web.example.org # the old one\n  Port 2222\n");

        SshConfig config = Read();

        Assert.Equal(["web"], config.Aliases);
        Assert.Equal(("web.example.org", 2222), (config.Resolve("web", 22).HostName, config.Resolve("web", 22).Port));
    }

    [Fact]
    public void AnUnknownHostTakesTheDefaults()
    {
        SshHostOptions other = Read().Resolve("other", 22);

        Assert.Equal(("other", "fallback", 22), (other.HostName, other.User, other.Port));
    }

    [Fact]
    public void TheAliasesAreTheConcreteHostNamesInOrder() =>
        Assert.Equal(["web", "nas", "jump-target"], Read().Aliases);

    [Fact]
    public void AConnectionTakesTheOptionsOfTheAliasItCameFrom()
    {
        Assert.True(VfsAuthority.TryCreate("deploy", "web.example.org", 2222, out VfsAuthority? web));
        Assert.True(VfsAuthority.TryCreate("ana", "a.example.org", 22, out VfsAuthority? typed));

        SshConfig config = Read();

        Assert.Equal(Key("web_key"), config.For(web, 22).IdentityFiles[0]);
        Assert.True(config.For(typed, 22).IdentitiesOnly);   // typed, not offered: its own name decides, as ssh ana@a.example.org
    }

    [Fact]
    public void NoFileIsAnEmptyConfig()
    {
        File.Delete(Path.Combine(Folder, "config"));

        SshConfig config = Read();

        Assert.Empty(config.Aliases);
        Assert.Equal(("h", "me", 22), (config.Resolve("h", 22).HostName, config.Resolve("h", 22).User, config.Resolve("h", 22).Port));
    }

    [Fact]
    public void AFileThatIncludesItselfStopsAtTheLimit()
    {
        File.WriteAllText(Path.Combine(Folder, "config"), "Include config\nHost loop\n  Port 2022\n");

        Assert.Equal(2022, Read().Resolve("loop", 22).Port);
    }

    [Fact]
    public void AFileThatCannotBeReadSaysSo()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            Assert.Skip("Unix permissions, for a user they bind.");
            return;
        }

        string file = Path.Combine(Folder, "config");
        File.SetUnixFileMode(file, UnixFileMode.None);
        try
        {
            Assert.IsType<SshConfigUnreadable>(SshConfig.Read(Folder, "me").Value);
        }
        finally
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public async Task TheSourceOffersEveryHostItCanReachAtItsServersRoot()
    {
        var source = new SshConfigSource(() => SshConfig.Read(Folder, "me"), "sftp", 22);

        ConnectionsListed listed = Assert.IsType<ConnectionsListed>((await source.ListAsync(TestContext.Current.CancellationToken)).Value);

        // jump-target needs a proxy this plugin does not have: left out.
        Assert.Equal(
            ["web=sftp://deploy@web.example.org:2222/", "nas=sftp://fallback@192.168.1.10:2200/"],
            listed.Connections.Select(offered => $"{offered.Name}={offered.Location.Scheme}://{offered.Location.Authority!.User}@{offered.Location.Authority.Host}:{offered.Location.Authority.Port}{offered.Location.Path}"));
        Assert.Equal("~/.ssh/config", source.Origin);
    }

    [Fact]
    public async Task AnUnreadableConfigIsSaidNotHidden()
    {
        var source = new SshConfigSource(() => new SshConfigUnreadable(), "sftp", 22);

        Assert.IsType<ConnectionsUnreadable>((await source.ListAsync(TestContext.Current.CancellationToken)).Value);
    }

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private string Key(string name) => Path.Combine(_home, ".ssh", name);

    private SshConfig Read() => Assert.IsType<SshConfig>(SshConfig.Read(Folder, "me").Value);
}
