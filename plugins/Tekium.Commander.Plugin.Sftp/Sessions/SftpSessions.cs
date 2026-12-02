using Renci.SshNet;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// One connection per server, shared by every call (docs/adr/0023). Connecting is single-flight: callers that arrive
/// while it runs wait for the same attempt, so a panel and a copy never ask for the same password twice. A caller that
/// gives up stops waiting, not the attempt others wait on. A failed attempt is not kept: the next call tries again.
/// A connection that dropped is replaced on the next call, never in the middle of one: a write is never retried.
/// </summary>
internal sealed class SftpSessions(SftpConnector connect) : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<VfsAuthority, Task<ConnectResult>> _sessions = [];
    private readonly CancellationTokenSource _closing = new();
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
                pending = connect(authority, _closing.Token);
                _sessions[authority] = pending;
            }
        }

        dropped?.Dispose();
        try
        {
            return await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task<ConnectResult>[] sessions;
        lock (_lock)
        {
            _closed = true;
            sessions = [.. _sessions.Values];
            _sessions.Clear();
        }

        // Stops attempts still connecting, and the questions they are waiting on.
        await _closing.CancelAsync().ConfigureAwait(false);
        foreach (Task<ConnectResult> session in sessions)
        {
            if (await session.ConfigureAwait(false) is { Value: Connected connected })
            {
                connected.Client.Dispose();
            }
        }

        _closing.Dispose();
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
