using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Sftp.Agent;
using Tekium.Commander.Plugin.Sftp.Config;
using Tekium.Commander.Plugin.Sftp.Connecting;
using Tekium.Commander.Plugin.Sftp.Files;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Tekium.Commander.Plugin.Sftp.Trust;

namespace Tekium.Commander.Plugin.Sftp;

/// <summary>
/// Remote folders over SFTP (docs/adr/0021, 0022, 0023). Registering touches no SSH.NET type: nothing of the library
/// loads until the first connection. Shutting down closes every connection, so the plugin can be unloaded.
/// </summary>
public sealed class SftpModule : ITekiumModule, IAsyncDisposable
{
    /// <summary>The scheme of SFTP locations.</summary>
    public const string SchemeName = "sftp";

    /// <summary>SSH's port when none is typed.</summary>
    public const int DefaultPort = 22;

    /// <summary>Overrides the OpenSSH folder the plugin reads (known_hosts, key files): for tests, which must never
    /// touch the user's own, and for portable setups.</summary>
    public const string SshFolderVariable = "TEKIUM_SSH_HOME";

    /// <summary>The agent's socket when <see cref="SshFolderVariable"/> is set; <c>SSH_AUTH_SOCK</c> is then ignored.</summary>
    public const string AgentSocketVariable = "TEKIUM_SSH_AUTH_SOCK";

    private SftpSessions? _sessions;

    /// <inheritdoc />
    public string Id => "tekium.sftp";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        string ssh = Environment.GetEnvironmentVariable(SshFolderVariable) is { Length: > 0 } folder
            ? folder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");

        // OpenSSH's files are only read; what the user accepts goes to our own (docs/adr/0021).
        var store = new HostKeyStore(
            [Path.Combine(ssh, "known_hosts"), Path.Combine(ssh, "known_hosts2")],
            registry.StorageDirectory is { } storage ? Path.Combine(storage, "known_hosts") : null);
        // ~/.ssh/config, read again at each use so an edit applies without a restart (docs/adr/0052). Unreadable, it
        // configures nothing: the defaults apply, as before there was one.
        string user = Environment.UserName;
        SshConfigRead ReadConfig() => SshConfig.Read(ssh, user);
        var connector = new SshConnector(
            store,
            registry.Prompts,
            new SshIdentities(SshIdentities.DefaultFiles(ssh)),
            Agent(),
            authority => ReadConfig().Value is SshConfig config ? config.For(authority, DefaultPort) : null);
        // Owned by the module from here: closed by DisposeAsync whether or not the scheme was free.
        _sessions = new SftpSessions(connector.ConnectAsync);
        if (registry.AddFileSystem(new SftpFileSystem(_sessions)).Value is Registered)
        {
            registry.AddRemoteScheme(new RemoteScheme(SchemeName, DefaultPort));
            registry.AddConnectionSource(new SshConfigSource(ReadConfig, SchemeName, DefaultPort));
            registry.AddRemoteSessions(new SftpOpenSessions(SchemeName, _sessions, connector.Forget));
        }
    }

    /// <summary>
    /// The user's agent, from <c>SSH_AUTH_SOCK</c>. With the OpenSSH folder overridden (tests), only
    /// <see cref="AgentSocketVariable"/> names one: a test never reaches the user's own agent (docs/adr/0021).
    /// </summary>
    private static SshAgent? Agent()
    {
        string? socket = Environment.GetEnvironmentVariable(SshFolderVariable) is { Length: > 0 }
            ? Environment.GetEnvironmentVariable(AgentSocketVariable)
            : Environment.GetEnvironmentVariable("SSH_AUTH_SOCK");
        return socket is { Length: > 0 } ? new SshAgent(socket) : null;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _sessions?.DisposeAsync() ?? ValueTask.CompletedTask;
}
