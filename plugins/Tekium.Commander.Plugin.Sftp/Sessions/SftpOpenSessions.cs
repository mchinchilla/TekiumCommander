using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// The SFTP sessions as the host sees them (docs/adr/0055): which servers are connected or connecting, and ending one,
/// which also forgets its password. No field of an SSH.NET type: registering it loads nothing of the library.
/// </summary>
/// <param name="scheme">The scheme the sessions serve.</param>
/// <param name="sessions">The connections.</param>
/// <param name="forgetPassword">Forgets the password kept for a server.</param>
internal sealed class SftpOpenSessions(string scheme, SftpSessions sessions, Func<VfsAuthority, bool> forgetPassword) : IRemoteSessions
{
    public string Scheme { get; } = scheme;

    public IReadOnlyList<RemoteSession> Open => sessions.Open;

    public event EventHandler? Changed
    {
        add => sessions.Changed += value;
        remove => sessions.Changed -= value;
    }

    public ValueTask DisconnectAsync(VfsAuthority authority, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authority);
        // First: an attempt about to retry must not sign in again with it.
        forgetPassword(authority);
        return sessions.DisconnectAsync(authority, cancellationToken);
    }
}
