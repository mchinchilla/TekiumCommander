using System.Diagnostics;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Plugin.Sftp.Agent;
using Tekium.Commander.Plugin.Sftp.Config;
using Tekium.Commander.Plugin.Sftp.Connecting;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Tekium.Commander.Plugin.Sftp.Trust;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.Sftp.Tests;

/// <summary>
/// Signing in with the agent's keys against a real OpenSSH server (docs/adr/0023 §3b). The agents are the test's own,
/// a real ssh-agent or a fake; the user's agent and ~/.ssh are never reached.
/// </summary>
public sealed class SshAgentSignInTests(ServerFixture fixture) : IClassFixture<ServerFixture>, IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tekium-agent-signin-" + Guid.NewGuid().ToString("N"));
    private readonly ScriptedPrompts _prompts = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SshTestServer Server => fixture.Server;

    private string Ssh => Path.Combine(_folder, "ssh");

    private string Keys => Path.Combine(_folder, "keys");

    private VfsAuthority Authority =>
        VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, Server.Port, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

    /// <summary>One key in all: SSH.NET signs the very first request, without asking the server first.</summary>
    [Fact]
    public async Task TheAgentsOnlyKeySignsInAskingNothing()
    {
        using OpenSshAgent agent = Agent();
        agent.Add(Authorized("ed25519"));

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath)));

        Assert.Empty(_prompts.Asked);
    }

    /// <summary>Several keys: each is offered first, and only the one the server accepts is signed.</summary>
    [Fact]
    public async Task TheKeyTheServerAcceptsSignsInAfterOneItRefuses()
    {
        using OpenSshAgent agent = Agent();
        agent.Add(Unauthorized("ed25519"));
        agent.Add(Authorized("ed25519"));

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath)));

        Assert.Empty(_prompts.Asked);
    }

    /// <summary>The server refuses SHA-1 RSA signatures (OpenSSH 8.8 and later): this signs in only with SHA-512.</summary>
    [Fact]
    public async Task AnRsaKeySignsInWithSha512()
    {
        using OpenSshAgent agent = Agent();
        agent.Add(Authorized("rsa"));

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath)));

        Assert.Empty(_prompts.Asked);
    }

    [Fact]
    public async Task AnEncryptedKeyFileTheAgentHoldsIsNeverAskedAbout()
    {
        using OpenSshAgent agent = Agent();
        string key = TestKeys.Generate(Ssh, "id_ed25519", "ed25519");
        agent.Add(key);
        TestKeys.Encrypt(key, "phrase");
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));

        // The server does not accept that key: what is asked next is the password, not the file's passphrase.
        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath)));

        Assert.Equal(["secret Password"], _prompts.Asked);
    }

    /// <summary>
    /// IdentitiesOnly in ~/.ssh/config (docs/adr/0052): the agent still offers the key an IdentityFile names, even when
    /// only its public half is on disk (a key kept by 1Password or Secretive), and nothing is asked.
    /// </summary>
    [Fact]
    public async Task WithIdentitiesOnlyTheAgentOffersTheKeyTheConfigNames()
    {
        using OpenSshAgent agent = Agent();
        agent.Add(Unauthorized("ed25519"));
        string key = Authorized("ed25519");
        agent.Add(key);
        File.Delete(key);   // only key.pub is left: the private half lives in the agent
        var options = new SshHostOptions(SshTestServer.Host, SshTestServer.User, Server.Port, [key + ".pub"], IdentitiesOnly: true, NeedsProxy: false);

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath), _ => options));

        Assert.Empty(_prompts.Asked);
    }

    [Theory]
    [InlineData("refuses")]
    [InlineData("never answers")]
    public async Task AnAgentThatDoesNotSignLeavesThePassword(string behavior)
    {
        byte[] blob = FakeSshAgent.BlobOf(Authorized("ed25519") + ".pub");
        using var agent = new FakeSshAgent(request => FakeSshAgent.TypeOf(request) == 11 ? FakeSshAgent.Identities(blob)
            : behavior == "refuses" ? FakeSshAgent.Failure() : null);
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));
        var clock = Stopwatch.StartNew();

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1))));

        Assert.Equal(["secret Password"], _prompts.Asked);
        Assert.True(agent.Requests >= 2, "the agent was never asked to sign");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
    }

    /// <summary>
    /// Servers cut the connection after a few failures (MaxAuthTries, 6 by default). Keys refused once are not offered
    /// again, so the password still gets its turn.
    /// </summary>
    [Fact]
    public async Task MoreKeysThanTheServerToleratesStillLeaveThePassword()
    {
        using OpenSshAgent agent = Agent();
        for (int i = 0; i < 8; i++)
        {
            agent.Add(Unauthorized("ed25519"));
        }

        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath)));

        Assert.Equal(["secret Password"], _prompts.Asked);
    }

    /// <summary>The agent's seventh key is the one the server accepts: keys go in rounds, and each gets its turn.</summary>
    [Fact]
    public async Task EveryAgentKeyGetsItsTurn()
    {
        using OpenSshAgent agent = Agent();
        for (int i = 0; i < 6; i++)
        {
            agent.Add(Unauthorized("ed25519"));
        }

        agent.Add(Authorized("ed25519"));

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath)));

        Assert.Empty(_prompts.Asked);
    }

    /// <summary>A server stricter than the default cuts the connection while keys are offered: that is a refusal of
    /// the keys, and the password is asked, never an unreachable server.</summary>
    [Fact]
    public async Task AServerThatCutsTheSignInShortAsksForThePassword()
    {
        using SshTestServer strict = Started(await SshTestServer.StartAsync("-o", "MaxAuthTries=2"));
        using OpenSshAgent agent = Agent();
        for (int i = 0; i < 4; i++)
        {
            agent.Add(Unauthorized("ed25519"));
        }

        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));
        VfsAuthority authority = VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, strict.Port, out VfsAuthority? a) ? a : throw new InvalidOperationException();

        await ConnectedAsync(Connector(new SshAgent(agent.SocketPath), strict, authority), authority);

        Assert.Equal(["secret Password"], _prompts.Asked);
    }

    /// <summary>Reading files and asking the agent block; the caller (the UI thread, say) must not wait on them.</summary>
    [Fact]
    public async Task ConnectingReturnsToTheCallerAtOnceWhileTheAgentStalls()
    {
        using var agent = new FakeSshAgent(_ => null);
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));
        SshConnector connector = Connector(new SshAgent(agent.SocketPath, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)));
        var clock = Stopwatch.StartNew();

        Task<ConnectResult> connecting = connector.ConnectAsync(Authority, Token);
        TimeSpan returned = clock.Elapsed;

        Assert.True(returned < TimeSpan.FromMilliseconds(500), $"the caller waited {returned}");
        Assert.IsType<Connected>((await connecting).Value);
        if ((await connecting).Value is Connected connected)
        {
            connected.Client.Dispose();
        }
    }

    /// <summary>
    /// Reconnecting with a password in memory, to a server that cuts the sign-in while keys are offered: the password
    /// was never tried, so it is neither forgotten nor asked again as if it had been refused.
    /// </summary>
    [Fact]
    public async Task APasswordTheServerNeverTriedIsKeptWhenItCutsTheSignIn()
    {
        using SshTestServer strict = Started(await SshTestServer.StartAsync("-o", "MaxAuthTries=2"));
        using OpenSshAgent agent = Agent();
        for (int i = 0; i < 4; i++)
        {
            agent.Add(Unauthorized("ed25519"));
        }

        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));
        VfsAuthority authority = VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, strict.Port, out VfsAuthority? a) ? a : throw new InvalidOperationException();
        SshConnector connector = Connector(new SshAgent(agent.SocketPath), strict, authority);

        await ConnectedAsync(connector, authority);
        await ConnectedAsync(connector, authority);   // after a drop

        Assert.Equal(["secret Password"], _prompts.Asked);
    }

    [Fact]
    public async Task NoAgentRunningIsTheUsualPassword()
    {
        _prompts.Secrets.Enqueue(new SecretGiven(SshTestServer.Password));

        await ConnectedAsync(Connector(new SshAgent(Path.Combine(_folder, "no-agent"))));

        Assert.Equal(["secret Password"], _prompts.Asked);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static OpenSshAgent Agent()
    {
        OpenSshAgent? agent = OpenSshAgent.TryStart(out string? problem);
        if (agent is null)
        {
            Assert.Skip("No ssh-agent: " + problem);
        }

        return agent;
    }

    private string Authorized(string type)
    {
        string key = TestKeys.Generate(Keys, Guid.NewGuid().ToString("N"), type);
        Server.Authorize(File.ReadAllText(key + ".pub"));
        return key;
    }

    private string Unauthorized(string type) => TestKeys.Generate(Keys, Guid.NewGuid().ToString("N"), type);

    /// <summary>The server started, or the test skipped, never passed, with the reason (no Docker).</summary>
    private static SshTestServer Started((SshTestServer? Server, string? Problem) start)
    {
        if (start.Server is null)
        {
            Assert.Skip("No SSH test server: " + start.Problem);
        }

        return start.Server;
    }

    private SshConnector Connector(SshAgent agent) => Connector(agent, Server, Authority);

    private SshConnector Connector(SshAgent agent, Func<VfsAuthority, SshHostOptions?> optionsFor) => Connector(agent, Server, Authority, optionsFor);

    private SshConnector Connector(SshAgent agent, SshTestServer server, VfsAuthority authority, Func<VfsAuthority, SshHostOptions?>? optionsFor = null)
    {
        Directory.CreateDirectory(Ssh);
        string knownHosts = Path.Combine(Ssh, "known_hosts");
        File.WriteAllText(knownHosts, $"{KnownHosts.NameOf(authority)} {server.PublicKey("ssh-ed25519")}\n");
        return new SshConnector(new HostKeyStore([knownHosts], null), _prompts, new SshIdentities(SshIdentities.DefaultFiles(Ssh)), agent, optionsFor);
    }

    private Task ConnectedAsync(SshConnector connector) => ConnectedAsync(connector, Authority);

    private static async Task ConnectedAsync(SshConnector connector, VfsAuthority authority)
    {
        ConnectResult result = await connector.ConnectAsync(authority, Token);
        Connected connected = Assert.IsType<Connected>(result.Value);
        using (connected.Client)
        {
            Assert.True(connected.Client.IsConnected);
            connected.Client.Disconnect();
        }
    }
}
