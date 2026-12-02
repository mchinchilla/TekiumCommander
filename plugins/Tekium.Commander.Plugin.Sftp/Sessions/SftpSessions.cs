using Renci.SshNet;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Files;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// One connection per server, shared by every call (docs/adr/0023). Connecting is single-flight: callers that arrive
/// while it runs wait for the same attempt, so a panel and a copy never ask for the same password twice. A caller that
/// gives up stops waiting, not the attempt others wait on. A failed attempt is not kept: the next call tries again.
/// A connection that dropped is replaced on the next call, never in the middle of one: a write is never retried.
/// </summary>
internal sealed class SftpSessions(SftpConnector connect, TimeSpan operationTimeout) : IAsyncDisposable
{
    /// <summary>How long one request may go unanswered before the connection counts as lost.</summary>
    public static readonly TimeSpan DefaultOperationTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How often an idle connection is checked, so a dead one is noticed before it is needed.</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(15);

    public SftpSessions(SftpConnector connect)
        : this(connect, DefaultOperationTimeout)
    {
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<VfsAuthority, Task<ConnectResult>> _sessions = [];
    private readonly CancellationTokenSource _closing = new();
    private readonly List<Task> _dropping = [];
    private bool _closed;

    public async ValueTask<ConnectResult> GetAsync(VfsAuthority authority, CancellationToken cancellationToken)
    {
        Task<ConnectResult> pending;
        SftpClient? dropped = null;
        lock (_lock)
        {
            if (_closed)
            {
                return new Cancelled();
            }

            if (!_sessions.TryGetValue(authority, out pending!) || IsSpent(pending, out dropped))
            {
                pending = BoundedAsync(connect(authority, _closing.Token));
                _sessions[authority] = pending;
            }
        }

        if (dropped is not null)
        {
            Close(dropped);
        }
        try
        {
            return await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }
    }

    /// <summary>
    /// Classifies a failure, and drops the connection when it was lost: every other call on it then fails at once
    /// instead of waiting out its own timeout, and the next call connects again.
    /// </summary>
    public SftpFailure Classify(SftpClient client, Exception exception)
    {
        SftpFailure failure = SftpFailure.Of(exception);
        if (failure.Fault == SftpFault.Lost)
        {
            Drop(client);
        }

        return failure;
    }

    private void Drop(SftpClient client)
    {
        lock (_lock)
        {
            foreach ((VfsAuthority authority, Task<ConnectResult> attempt) in _sessions)
            {
                if (attempt.IsCompletedSuccessfully && attempt.Result.Value is Connected connected && ReferenceEquals(connected.Client, client))
                {
                    _sessions.Remove(authority);
                    // Closing a stalled connection can itself wait for the timeout: not on the caller's time.
                    _dropping.Add(Task.Run(() => Close(client)));
                    return;
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task<ConnectResult>[] sessions;
        Task[] dropping;
        lock (_lock)
        {
            _closed = true;
            sessions = [.. _sessions.Values];
            _sessions.Clear();
            dropping = [.. _dropping];
        }

        await Task.WhenAll(dropping).ConfigureAwait(false);

        // Stops attempts still connecting, and the questions they are waiting on.
        await _closing.CancelAsync().ConfigureAwait(false);
        foreach (Task<ConnectResult> session in sessions)
        {
            if (await session.ConfigureAwait(false) is { Value: Connected connected })
            {
                Close(connected.Client);
            }
        }

        _closing.Dispose();
    }

    /// <summary>
    /// Every accepted connection gets the same bounds, set here so no connector can forget them: a server that stops
    /// answering without closing the connection must end a call, not hang it.
    /// </summary>
    private async Task<ConnectResult> BoundedAsync(Task<ConnectResult> attempt)
    {
        ConnectResult result = await attempt.ConfigureAwait(false);
        if (result.Value is Connected connected)
        {
            connected.Client.OperationTimeout = operationTimeout;
            connected.Client.KeepAliveInterval = KeepAlive;
        }

        return result;
    }

    /// <summary>
    /// Disconnects, then disposes: disposing alone leaves SSH.NET's receiving thread running plugin code, and the
    /// plugin's context could never be collected (docs/adr/0021).
    /// </summary>
    private static void Close(SftpClient client)
    {
        try
        {
            if (client.IsConnected)
            {
                client.Disconnect();
            }
        }
        catch (Exception exception) when (SftpFailure.IsExpected(exception, client))
        {
            // Already gone: nothing to tell anyone.
        }

        client.Dispose();
    }

    /// <summary>A finished attempt that cannot serve: it failed, or its connection dropped since.</summary>
    private static bool IsSpent(Task<ConnectResult> attempt, out SftpClient? dropped)
    {
        dropped = null;
        if (!attempt.IsCompleted)
        {
            return false;
        }

        if (attempt.Result.Value is Connected connected)
        {
            if (connected.Client.IsConnected)
            {
                return false;
            }

            dropped = connected.Client;
        }

        return true;
    }
}
