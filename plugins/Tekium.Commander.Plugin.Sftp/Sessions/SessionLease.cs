using Renci.SshNet;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// One use of a connection, by a call or an open handle (docs/adr/0024 §5). While any lease is held, retiring the
/// connection waits instead of cutting the others off. Disposing twice is harmless.
/// </summary>
internal sealed class SessionLease : IDisposable
{
    private readonly SftpSessions _sessions;
    private readonly SessionUsage _usage;
    private int _released;

    internal SessionLease(SftpSessions sessions, SftpClient client, SessionUsage usage)
    {
        _sessions = sessions;
        _usage = usage;
        Client = client;
    }

    public SftpClient Client { get; }

    /// <summary>What the uploads on this connection may send without an answer, together.</summary>
    public UploadBudget Budget => _usage.Budget;

    /// <summary>Another lease on the same connection, for a handle that outlives the call that opened it.</summary>
    public SessionLease Hold() => _sessions.Hold(Client, _usage);

    /// <summary>
    /// Releases this lease and retires the connection (<see cref="SftpSessions.RetireAndRelease"/>): the close, when this
    /// was the last lease; completed otherwise.
    /// </summary>
    public Task RetireAsync() =>
        Interlocked.Exchange(ref _released, 1) == 0 ? _sessions.RetireAndRelease(Client, _usage) : Task.CompletedTask;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
        {
            _sessions.Release(Client, _usage);
        }
    }
}
