using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugins.Tests;

/// <summary>
/// The SFTP plugin is the first with dependencies of its own: they must load from its folder, into its context, and
/// leave with it (docs/adr/0023).
/// </summary>
public sealed class SftpPluginTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "plugins", "sftp");

    [Fact]
    public void ItShipsItsDependenciesButNotTheContract()
    {
        Assert.True(File.Exists(Path.Combine(Folder, "Renci.SshNet.dll")));
        Assert.True(File.Exists(Path.Combine(Folder, "BouncyCastle.Cryptography.dll")));
        Assert.False(File.Exists(Path.Combine(Folder, "Tekium.Commander.Abstractions.dll")));
    }

    [Fact]
    public async Task ItRegistersSftpAsRemoteLoadsSshNetFromItsOwnFolderAndIsCollected()
    {
        var catalog = new ModuleCatalog();
        var host = new PluginHost(catalog);

        WeakReference context = await LoadInspectAndUnloadAsync(host, catalog);
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the SFTP plugin's load context is still referenced after unloading");
        Assert.False(catalog.TryGetDefaultPort("sftp", out _));
    }

    [Fact]
    public void ItOffersTheHostsOfTheConfigAndWhatWasListedDoesNotKeepItLoaded()
    {
        // The plugin reads only the folder TEKIUM_SSH_HOME names: never the user's own ~/.ssh (docs/adr/0052).
        string scratch = Directory.CreateTempSubdirectory("tekium-sftp-config-").FullName;
        string? before = Environment.GetEnvironmentVariable("TEKIUM_SSH_HOME");
        try
        {
            Directory.CreateDirectory(Path.Combine(scratch, "ssh"));
            File.WriteAllText(Path.Combine(scratch, "ssh", "config"), "Host web\n  HostName web.example.org\n  User deploy\n  Port 2222\n");
            Environment.SetEnvironmentVariable("TEKIUM_SSH_HOME", Path.Combine(scratch, "ssh"));
            var catalog = new ModuleCatalog();
            var host = new PluginHost(catalog);

            (WeakReference context, List<(string Name, VfsPath Location)> kept) = ListAndUnload(host, catalog);
            for (int i = 0; context.IsAlive && i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(context.IsAlive, "the SFTP plugin's context is still referenced by the servers it listed");
            Assert.Empty(catalog.ConnectionSources);
            (string name, VfsPath location) = Assert.Single(kept);
            Assert.Equal("web", name);
            Assert.Equal(("deploy", "web.example.org", 2222), (location.Authority?.User, location.Authority?.Host, location.Authority?.Port));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEKIUM_SSH_HOME", before);
            Directory.Delete(scratch, recursive: true);
        }
    }

    /// <summary>Lists as the connections window does, copying names and locations, then unloads.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, List<(string Name, VfsPath Location)> Kept) ListAndUnload(PluginHost host, ModuleCatalog catalog)
    {
        Assert.Equal(new PluginLoaded("tekium.sftp"), host.Load(Folder).Value);
        RegisteredConnectionSource source = Assert.Single(catalog.ConnectionSources);
        Assert.Equal("~/.ssh/config", source.Source.Origin);
        ConnectionListResult result = source.Source.ListAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();
        var kept = new List<(string Name, VfsPath Location)>();
        foreach (OfferedConnection offered in Assert.IsType<ConnectionsListed>(result.Value).Connections)
        {
            kept.Add((offered.Name, offered.Location));
        }

        PluginUnloading unloading = Assert.IsType<PluginUnloading>(host.UnloadAsync("tekium.sftp").GetAwaiter().GetResult().Value);
        return (unloading.Context, kept);
    }

    /// <summary>
    /// A connected SSH.NET client runs plugin code on its receiving thread, which roots the plugin's context: only the
    /// module's shutdown, closing every connection, lets it go (docs/adr/0021).
    /// </summary>
    [Fact]
    public async Task ConnectedToARealServerThenUnloadedItIsCollected()
    {
        using SshTestServer server = Started(await SshTestServer.StartAsync());
        string scratch = Path.Combine(Path.GetTempPath(), "tekium-sftp-plugin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(scratch, "ssh"));
        await File.WriteAllTextAsync(Path.Combine(scratch, "ssh", "known_hosts"), $"[{SshTestServer.Host}]:{server.Port} {server.PublicKey("ssh-ed25519")}\n", TestContext.Current.CancellationToken);
        string? before = Environment.GetEnvironmentVariable("TEKIUM_SSH_HOME");
        string? userAgent = Environment.GetEnvironmentVariable("SSH_AUTH_SOCK");
        // Stands for the user's agent: with the OpenSSH folder overridden it must never be asked. The test's agent is.
        using var theirs = new FakeSshAgent(_ => FakeSshAgent.Identities());
        using var ours = new FakeSshAgent(_ => FakeSshAgent.Identities());
        Environment.SetEnvironmentVariable("TEKIUM_SSH_HOME", Path.Combine(scratch, "ssh"));
        Environment.SetEnvironmentVariable("SSH_AUTH_SOCK", theirs.SocketPath);
        Environment.SetEnvironmentVariable("TEKIUM_SSH_AUTH_SOCK", ours.SocketPath);
        try
        {
            var relay = new PromptRelay();
            var prompts = new PasswordPrompts();
            relay.Attach(prompts);
            var catalog = new ModuleCatalog(relay, Path.Combine(scratch, "modules"));
            var host = new PluginHost(catalog);

            WeakReference context = ConnectListAndUnload(host, catalog, server.Port);
            for (int i = 0; context.IsAlive && i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(context.IsAlive, "the SFTP plugin's context is still referenced after a real connection and unloading");
            // Once to connect, once more after disconnecting: the password was forgotten (docs/adr/0055).
            Assert.Equal(2, prompts.Passwords);
            Assert.Equal(0, theirs.Requests);
            Assert.True(ours.Requests > 0, "the test's agent was never asked");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEKIUM_SSH_HOME", before);
            Environment.SetEnvironmentVariable("SSH_AUTH_SOCK", userAgent);
            Environment.SetEnvironmentVariable("TEKIUM_SSH_AUTH_SOCK", null);
            Directory.Delete(scratch, recursive: true);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ConnectListAndUnload(PluginHost host, ModuleCatalog catalog, int port)
    {
        Assert.Equal(new PluginLoaded("tekium.sftp"), host.Load(Folder).Value);
        Assert.True(catalog.TryGetFileSystem("sftp", out IFileSystemProvider? provider));
        VfsAuthority authority = VfsAuthority.TryCreate(SshTestServer.User, SshTestServer.Host, port, out VfsAuthority? a) ? a : throw new InvalidOperationException();

        // Waited synchronously: an async helper's state would outlive the call and could root the plugin.
        int changes = 0;
        catalog.SessionsChanged += (_, _) => Interlocked.Increment(ref changes);   // as the window listens
        var home = new VfsPath("sftp", SshTestServer.Home) { Authority = authority };
        ListResult listed = provider.ListAsync(home, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        using (Assert.IsType<Listed>(listed.Value).Listing)
        {
        }

        // Seen as connected, ended, and connected again on the next listing (docs/adr/0055).
        Assert.True(catalog.TryGetRemoteSessions("sftp", out IRemoteSessions? sessions));
        Assert.Equal([new RemoteSession(authority, IsConnected: true)], sessions.Open);
        sessions.DisconnectAsync(authority, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        Assert.Empty(sessions.Open);
        listed = provider.ListAsync(home, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        using (Assert.IsType<Listed>(listed.Value).Listing)
        {
        }

        Assert.Single(sessions.Open);
        sessions = null;

        PluginUnloading unloading = Assert.IsType<PluginUnloading>(host.UnloadAsync("tekium.sftp").GetAwaiter().GetResult().Value);
        Assert.Null(unloading.ShutdownProblem);
        return unloading.Context;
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> LoadInspectAndUnloadAsync(PluginHost host, ModuleCatalog catalog)
    {
        Assert.Equal(new PluginLoaded("tekium.sftp"), host.Load(Folder).Value);
        Assert.True(catalog.TryGetDefaultPort("sftp", out int port));
        Assert.Equal(22, port);
        // Asking which sessions are open, as the window does when a module loads, loads no SSH.NET either (docs/adr/0055).
        Assert.True(catalog.TryGetRemoteSessions("sftp", out IRemoteSessions? sessions));
        Assert.Empty(sessions.Open);
        Inspect();
        return Assert.IsType<PluginUnloading>((await host.UnloadAsync("tekium.sftp")).Value).Context;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Inspect()
    {
        AssemblyLoadContext context = Assert.Single(AssemblyLoadContext.All, c => c.Name == "Tekium.Commander.Plugin.Sftp");

        // Registering touched no SSH.NET type: the library loads on the first connection, not at startup.
        Assert.DoesNotContain(context.Assemblies, a => a.GetName().Name == "Renci.SshNet");

        Assembly ssh = context.LoadFromAssemblyName(new AssemblyName("Renci.SshNet"));
        Assert.Same(context, AssemblyLoadContext.GetLoadContext(ssh));
        Assert.Equal(Path.GetFullPath(Folder), Path.GetDirectoryName(ssh.Location));
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "Renci.SshNet");
    }

    /// <summary>Gives the test password; any host key question is declined (the key is already known).</summary>
    private sealed class PasswordPrompts : IUserPrompts
    {
        public ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken) =>
            ValueTask.FromResult<HostKeyAnswer>(new Declined());

        public int Passwords;

        public ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken)
        {
            if (question.Kind == SecretKind.Password)
            {
                Interlocked.Increment(ref Passwords);
            }

            return ValueTask.FromResult<SecretAnswer>(new SecretGiven(SshTestServer.Password));
        }
    }
}
