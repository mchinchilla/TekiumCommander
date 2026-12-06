using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;

namespace Tekium.Commander.Plugin.Sftp.Config;

/// <summary>
/// The hosts of <c>~/.ssh/config</c> for the connections window (docs/adr/0052): each concrete <c>Host</c> name,
/// resolved as <c>ssh -G</c> would, at its server's root. A host behind a <c>ProxyJump</c> or <c>ProxyCommand</c> is
/// left out: this plugin cannot reach it, and offering it would only fail.
/// </summary>
/// <param name="read">Reads the config now; it is read each time the window opens.</param>
/// <param name="scheme">The scheme the locations are on.</param>
/// <param name="defaultPort">The port when the config names none.</param>
internal sealed class SshConfigSource(Func<SshConfigRead> read, string scheme, int defaultPort) : IConnectionSource
{
    /// <summary>A path, shown as OpenSSH users write it: never translated.</summary>
    public string Origin => "~/.ssh/config";

    public async ValueTask<ConnectionListResult> ListAsync(CancellationToken cancellationToken)
    {
        // Off the caller's thread: the file, and any it includes, are read synchronously.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        if (cancellationToken.IsCancellationRequested)
        {
            return new Abstractions.Listing.Cancelled();
        }

        // A switch expression, not a statement: the C# 15 preview compiler emitted invalid IL in Release for a union
        // switch statement that ends the method (InvalidProgramException in CI, never in Debug).
        return read() switch
        {
            SshConfig config => Listed(config),
            SshConfigUnreadable => new ConnectionsUnreadable(),
        };
    }

    private ConnectionsListed Listed(SshConfig config)
    {
        var offered = new List<OfferedConnection>(config.Aliases.Count);
        foreach (string alias in config.Aliases)
        {
            SshHostOptions options = config.Resolve(alias, defaultPort);
            if (!options.NeedsProxy && VfsAuthority.TryCreate(options.User, options.HostName, options.Port, out VfsAuthority? authority))
            {
                offered.Add(new OfferedConnection(alias, new VfsPath(scheme, "/") { Authority = authority }));
            }
        }

        return new ConnectionsListed(offered.ToArray());
    }
}
