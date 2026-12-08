namespace Tekium.Commander.Abstractions.Connections;

/// <summary>
/// The sessions a remote file system holds open, so the user can see them and end them (docs/adr/0055, contract 0.17).
/// The host copies what it reads and keeps nothing of the module's: unloading the module frees it.
/// </summary>
public interface IRemoteSessions
{
    /// <summary>The scheme whose servers these are, as registered with <see cref="Modules.IModuleRegistry.AddRemoteScheme"/>.</summary>
    string Scheme { get; }

    /// <summary>The servers connected or connecting now, read at the moment of the call. Safe on any thread.</summary>
    IReadOnlyList<RemoteSession> Open { get; }

    /// <summary>
    /// Raised on any thread when <see cref="Open"/> may have changed: a session opened, closed or was lost, or an
    /// attempt began or ended. Possibly more than once for one change; the handler reads <see cref="Open"/> again.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>
    /// Ends the session with <paramref name="authority"/>: an attempt still connecting stops, a connection closes, and
    /// what the module remembers to sign in there again without asking (a password) is forgotten. Calls still using
    /// the connection end as a lost connection. Nothing to end is not an error; after the module shut down it does nothing.
    /// </summary>
    /// <param name="authority">The server.</param>
    /// <param name="cancellationToken">Stops waiting for the connection to close; it is closed anyway.</param>
    /// <returns>Completes once the connection is closed.</returns>
    ValueTask DisconnectAsync(VfsAuthority authority, CancellationToken cancellationToken);
}
