using System.Diagnostics;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Plugin.Sftp.Config;
using Tekium.Commander.Plugin.Sftp.Connecting;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Tekium.Commander.Plugin.Sftp.Trust;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>
/// Host keys and credentials against a real OpenSSH server (docs/adr/0021, 0023). Every file lives in a temporary
/// folder: the user's ~/.ssh is never read or written.
/// </summary>
public sealed class SshConnectorTests(ServerFixture fixture) : IClassFixture<ServerFixture>, IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tekium-ssh-test-" + Guid.NewGuid().ToString("N"));
    private readonly ScriptedPrompts _prompts = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SshTestServer Server => fixture.Server;

    private string OpenSshFile => Path.Combine(_folder, "ssh", "known_hosts");

    private string OwnFile => Path.Combine(_folder, "own", "known_hosts");

    private string Name => KnownHosts.NameOf(Authority);

    private VfsAuthority Authority =>
        VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, Server.Port, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

    [Fact]
    public async Task AnUnknownHostIsAskedWithItsFingerprintAndRememberedOnlyInOurFile()
    {
        WriteOpenSsh("other.example.com " + Server.PublicKey("ssh-ed25519"));
        DateTime before = File.GetLastWriteTimeUtc(OpenSshFile);
        _prompts.HostKeys.Enqueue(new HostKeyTrusted(Remember: true));
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));

        await ConnectedAsync(Connector());

        Assert.Equal([$"host ssh-ed25519 SHA256:{Server.HostKeyFingerprint}", "secret Password"], _prompts.Asked);
        Assert.Contains($"{Name} {Server.PublicKey("ssh-ed25519")}", await File.ReadAllTextAsync(OwnFile, Token), StringComparison.Ordinal);
        Assert.Equal(before, File.GetLastWriteTimeUtc(OpenSshFile));
        Assert.DoesNotContain(Name, await File.ReadAllTextAsync(OpenSshFile, Token), StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(OwnFile));
        }

        // A fresh start of the plugin: the key is known, only the password is asked again.
        _prompts.Asked.Clear();
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));
        await ConnectedAsync(Connector());
        Assert.Equal(["secret Password"], _prompts.Asked);
    }

    /// <summary>
    /// The user trusts the key they saw, not whatever the next handshake brings. If the server's key changes while the
    /// question is open (someone stepping in between), the new key is never accepted: remembered, the key seen is now
    /// known and the new one is a changed key, refused unasked; trusted once, the new one is a new question.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheKeyTheUserSawIsAcceptedOnTheNextAttempt(bool remember)
    {
        using SshTestServer server = Started(await SshTestServer.StartAsync());
        VfsAuthority authority = VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, server.Port, out VfsAuthority? a) ? a : throw new InvalidOperationException();
        string? replaced = null;
        _prompts.WhileAskingHostKey = () =>
        {
            _prompts.WhileAskingHostKey = null;
            replaced = server.ReplaceHostKey();
        };
        _prompts.HostKeys.Enqueue(new HostKeyTrusted(remember));
        string seen = $"host ssh-ed25519 SHA256:{server.HostKeyFingerprint}";

        ConnectResult result = await Connector().ConnectAsync(authority, Token);

        Assert.NotNull(replaced);
        Assert.NotEqual("SHA256:" + server.HostKeyFingerprint, replaced);
        if (remember)
        {
            Assert.Equal([seen], _prompts.Asked);
            Assert.Equal(new ConnectRefused(UnavailableReason.HostKeyChanged), result.Value);
            string own = await File.ReadAllTextAsync(OwnFile, Token);
            Assert.Contains(server.PublicKey("ssh-ed25519").Split(' ')[1], own, StringComparison.Ordinal);
            Assert.Single(own.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }
        else
        {
            Assert.Equal([seen, $"host ssh-ed25519 {replaced}"], _prompts.Asked);
            Assert.Equal(new ConnectRefused(UnavailableReason.HostKeyDeclined), result.Value);
            Assert.False(File.Exists(OwnFile));
        }
    }

    [Fact]
    public async Task AKeyTrustedForThisSessionOnlyIsNotWritten()
    {
        _prompts.HostKeys.Enqueue(new HostKeyTrusted(Remember: false));
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));

        await ConnectedAsync(Connector());

        Assert.False(File.Exists(OwnFile));
    }

    [Fact]
    public async Task ADeclinedHostKeyConnectsNothingAndAsksNothingMore()
    {
        _prompts.HostKeys.Enqueue(new Declined());

        Assert.Equal(new ConnectRefused(UnavailableReason.HostKeyDeclined), (await Connector().ConnectAsync(Authority, Token)).Value);

        Assert.Single(_prompts.Asked);
        Assert.False(File.Exists(OwnFile));
    }

    [Theory]
    [InlineData("other key")]
    [InlineData("revoked")]
    [InlineData("other type the server lacks")]
    public async Task AChangedOrRevokedKeyIsRefusedWithoutAsking(string known)
    {
        string line = known switch
        {
            "other key" => $"{Name} ssh-ed25519 {Convert.ToBase64String(KnownHostsTests.Blob("ssh-ed25519", 9))}",
            "revoked" => $"{Name} {Server.PublicKey("ssh-ed25519")}\n@revoked {Name} {Server.PublicKey("ssh-ed25519")}",
            _ => $"{Name} ecdsa-sha2-nistp256 {Convert.ToBase64String(KnownHostsTests.Blob("ecdsa-sha2-nistp256", 9))}",
        };
        WriteOpenSsh(line);

        Assert.Equal(new ConnectRefused(UnavailableReason.HostKeyChanged), (await Connector().ConnectAsync(Authority, Token)).Value);
        Assert.Empty(_prompts.Asked);
    }

    [Fact]
    public async Task OnlyTheKnownTypeIsNegotiatedSoAnotherTypeNeverLooksChanged()
    {
        // The server has ed25519 and RSA keys and would pick ed25519; only RSA is known.
        WriteOpenSsh($"{Name} {Server.PublicKey("ssh-rsa")}");
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));

        await ConnectedAsync(Connector());

        Assert.Equal(["secret Password"], _prompts.Asked);
    }

    [Fact]
    public async Task AWrongPasswordIsAskedAgainAndTheRightOneIsKeptForReconnecting()
    {
        WriteOpenSsh($"{Name} {Server.PublicKey("ssh-ed25519")}");
        _prompts.Secrets.Enqueue(new SecretGiven("wrong"));
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));
        SshConnector connector = Connector();

        await ConnectedAsync(connector);
        await ConnectedAsync(connector);   // after a drop: nothing asked

        Assert.Equal(["secret Password", "secret Password again"], _prompts.Asked);
    }

    [Fact]
    public async Task ADeclinedPasswordFailsAuthentication()
    {
        WriteOpenSsh($"{Name} {Server.PublicKey("ssh-ed25519")}");

        Assert.Equal(new ConnectRefused(UnavailableReason.AuthenticationFailed), (await Connector().ConnectAsync(Authority, Token)).Value);
    }

    [Fact]
    public async Task ACancelledQuestionCancelsTheConnection()
    {
        _prompts.HostKeys.Enqueue(new Cancelled());

        Assert.IsType<Cancelled>((await Connector().ConnectAsync(Authority, Token)).Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AKeyFileSignsInAndAnEncryptedOneAsksItsPassphraseOnce(bool encrypted)
    {
        WriteOpenSsh($"{Name} {Server.PublicKey("ssh-ed25519")}");
        string key = Path.Combine(_folder, "ssh", "id_ed25519");
        Keygen("-q", "-t", "ed25519", "-N", encrypted ? "phrase" : "", "-f", key);
        Server.Authorize(await File.ReadAllTextAsync(key + ".pub", Token));
        if (encrypted)
        {
            _prompts.Secrets.Enqueue(new SecretGiven("phrase"));
        }

        SshConnector connector = Connector();
        await ConnectedAsync(connector);
        await ConnectedAsync(connector);

        Assert.Equal(encrypted ? ["secret KeyPassphrase id_ed25519"] : [], _prompts.Asked);
    }

    [Fact]
    public async Task AnIdentityFileFromTheConfigSignsInWithoutAPassword()
    {
        // A key under a name OpenSSH would never try on its own: only ~/.ssh/config makes it this server's (docs/adr/0052).
        WriteOpenSsh($"{Name} {Server.PublicKey("ssh-ed25519")}");
        string ssh = Path.Combine(_folder, "ssh");
        string key = Path.Combine(ssh, "work_key");
        Keygen("-q", "-t", "ed25519", "-N", "", "-f", key);
        Server.Authorize(await File.ReadAllTextAsync(key + ".pub", Token));
        await File.WriteAllTextAsync(
            Path.Combine(ssh, "config"),
            $"Host test-server\n  HostName {SshTestServer.Host}\n  Port {Server.Port}\n  User {SshTestServer.User}\n  IdentityFile ~/ssh/work_key\n",
            Token);

        // Without the config the key is not offered: the password is asked, and declined here.
        Assert.Equal(new ConnectRefused(UnavailableReason.AuthenticationFailed), (await Connector().ConnectAsync(Authority, Token)).Value);
        Assert.Contains("secret Password", _prompts.Asked);

        _prompts.Asked.Clear();
        var configured = new SshConnector(
            new HostKeyStore([OpenSshFile], OwnFile),
            _prompts,
            new SshIdentities(SshIdentities.DefaultFiles(ssh)),
            null,
            authority => SshConfig.Read(ssh, "nobody").Value is SshConfig config ? config.For(authority, 22) : null);
        await ConnectedAsync(configured);
        Assert.Empty(_prompts.Asked);
    }

    [Fact]
    public async Task AClosedPortIsUnreachableAndAsksNothing()
    {
        VfsAuthority closed = VfsAuthority.TryCreate("u", "127.0.0.1", 1, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

        Assert.Equal(new ConnectRefused(UnavailableReason.Unreachable), (await Connector().ConnectAsync(closed, Token)).Value);
        Assert.Empty(_prompts.Asked);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>The server started, or the test skipped, never passed, with the reason (no Docker).</summary>
    private static SshTestServer Started((SshTestServer? Server, string? Problem) start)
    {
        if (start.Server is null)
        {
            Assert.Skip("No SSH test server: " + start.Problem);
        }

        return start.Server;
    }

    private SshConnector Connector() =>
        new(new HostKeyStore([OpenSshFile], OwnFile), _prompts, new SshIdentities(SshIdentities.DefaultFiles(Path.Combine(_folder, "ssh"))), null);

    private async Task ConnectedAsync(SshConnector connector)
    {
        ConnectResult result = await connector.ConnectAsync(Authority, Token);
        Connected connected = Assert.IsType<Connected>(result.Value);
        using (connected.Client)
        {
            Assert.True(connected.Client.IsConnected);
            connected.Client.Disconnect();
        }
    }

    private void WriteOpenSsh(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OpenSshFile)!);
        File.WriteAllText(OpenSshFile, text + "\n");
    }

    private static void Keygen(params string[] arguments)
    {
        var start = new ProcessStartInfo("ssh-keygen") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
