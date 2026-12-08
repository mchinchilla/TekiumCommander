using System.Runtime.CompilerServices;
using Renci.SshNet;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Files;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>
/// One connection per server, shared by every call (docs/adr/0023). Connecting is single-flight: callers that arrive
/// while it runs wait for the same attempt, so a panel and a copy never ask for the same password twice. A caller that
/// gives up stops waiting, not the attempt others wait on. A failed attempt is not kept: the next call tries again.
/// A connection that dropped is replaced on the next call, never in the middle of one: a write is never retried.
/// <para>
/// Calls and open handles hold a <see cref="SessionLease"/> (docs/adr/0024 §5): a connection retired because it holds
/// something only closing releases stops being handed out at once, and closes when the last lease on it ends, so files
/// copied alongside are not cut off. A lost connection closes at once: the others are failing already.
/// </para>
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

    /// <summary>Attempts still connecting, each cancellable on its own so disconnecting stops one (docs/adr/0055).</summary>
    private readonly Dictionary<VfsAuthority, PendingAttempt> _attempts = [];
    private readonly CancellationTokenSource _closing = new();
    private readonly List<Task> _dropping = [];
    /// <summary>
    /// By client, compared by reference. Keyed as object: a field of a type over SftpClient would load SSH.NET when the
    /// plugin registers, and it loads on the first connection (docs/adr/0023 §1).
    /// </summary>
    private readonly Dictionary<object, SessionUsage> _usage = new(ReferenceEqualityComparer.Instance);
    private bool _closed;

    /// <summary>
    /// Raised off the caller's thread, never under the lock, when <see cref="Open"/> may have changed (docs/adr/0055).
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>The servers connected or connecting now (docs/adr/0055).</summary>
    public IReadOnlyList<RemoteSession> Open
    {
        get
        {
            lock (_lock)
            {
                if (_closed || _sessions.Count == 0)
                {
                    return [];   // no connection yet: SSH.NET stays unloaded
                }

                var open = new List<RemoteSession>(_sessions.Count);
                foreach ((VfsAuthority authority, Task<ConnectResult> attempt) in _sessions)
                {
                    if (!attempt.IsCompleted)
                    {
                        open.Add(new RemoteSession(authority, IsConnected: false));
                    }
                    else if (IsLive(attempt))
                    {
                        open.Add(new RemoteSession(authority, IsConnected: true));
                    }
                }

                return open;
            }
        }
    }

    /// <summary>
    /// Ends what this holds for <paramref name="authority"/> (docs/adr/0055): an attempt still connecting is cancelled,
    /// and a connection closes at once; leases still out on it end as a lost connection. Nothing there: nothing done.
    /// </summary>
    public async ValueTask DisconnectAsync(VfsAuthority authority, CancellationToken cancellationToken)
    {
        CancellationTokenSource? cancelling = null;
        Task<ConnectResult>? connected = null;
        lock (_lock)
        {
            if (_closed)
            {
                return;
            }

            if (_attempts.Remove(authority, out PendingAttempt? attempt))
            {
                // Ours from here: the attempt no longer disposes it, and closes what it connects, if anything.
                attempt.Abandoned = true;
                cancelling = attempt.Cancel;
                _sessions.Remove(authority);
            }
            else if (_sessions.TryGetValue(authority, out Task<ConnectResult>? done))
            {
                if (done.IsCompletedSuccessfully && IsLive(done))
                {
                    connected = done;
                }
                else
                {
                    _sessions.Remove(authority);   // failed, or dropped: nothing to close
                }
            }
        }

        if (cancelling is not null)
        {
            await cancelling.CancelAsync().ConfigureAwait(false);
            cancelling.Dispose();
        }

        Task? closing = connected is null ? null : CloseConnected(await connected.ConfigureAwait(false));
        Notify();
        if (closing is not null)
        {
            try
            {
                await closing.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Closed anyway, off the caller's time.
            }
        }
    }

    /// <summary>Apart, so reading <see cref="Open"/> before any connection does not load SSH.NET.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsLive(Task<ConnectResult> attempt) =>
        attempt.IsCompletedSuccessfully && attempt.Result.Value is Connected connected && connected.Client.IsConnected;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Task? CloseConnected(ConnectResult result) =>
        result.Value is Connected connected ? CloseIfCurrent(connected.Client) : null;

    /// <summary>On the pool: never under the lock, never on the caller's thread (which may be SSH.NET's).</summary>
    private void Notify()
    {
        if (Changed is not null)
        {
            _ = Task.Run(() => Changed?.Invoke(this, EventArgs.Empty));
        }
    }

    /// <summary>
    /// A use of the server's connection, connecting if needed: the connection, held until the lease is disposed, or why
    /// there is none (<see cref="ConnectRefused"/>, <see cref="Cancelled"/>).
    /// </summary>
    public async ValueTask<(SessionLease? Lease, ConnectResult Result)> LeaseAsync(VfsAuthority authority, CancellationToken cancellationToken)
    {
        while (true)
        {
            ConnectResult result = await GetAsync(authority, cancellationToken).ConfigureAwait(false);
            if (result.Value is not Connected connected)
            {
                return (null, result);
            }

            lock (_lock)
            {
                if (IsCurrent(authority, connected.Client))
                {
                    if (!_usage.TryGetValue(connected.Client, out SessionUsage? usage))
                    {
                        usage = new SessionUsage(Files.UploadSource.MaxInFlight);
                        _usage[connected.Client] = usage;
                    }

                    usage.Count++;
                    return (new SessionLease(this, connected.Client, usage), result);
                }
            }

            // Retired or dropped since it was handed out: the next round connects again.
            if (cancellationToken.IsCancellationRequested)
            {
                return (null, new Cancelled());
            }
        }
    }

    /// <summary>Another lease on a connection a live lease already holds: it cannot be closing for retirement.</summary>
    internal SessionLease Hold(SftpClient client, SessionUsage usage)
    {
        lock (_lock)
        {
            usage.Count++;
        }

        return new SessionLease(this, client, usage);
    }

    internal void Release(SftpClient client, SessionUsage usage)
    {
        lock (_lock)
        {
            usage.Count--;
            if (usage.Count == 0 && usage.Retiring && !usage.Closing)
            {
                StartClosing(client, usage);
            }
        }
    }

    public async ValueTask<ConnectResult> GetAsync(VfsAuthority authority, CancellationToken cancellationToken)
    {
        Task<ConnectResult> pending;
        SftpClient? dropped = null;
        bool started = false;
        lock (_lock)
        {
            if (_closed)
            {
                return new Cancelled();
            }

            if (!_sessions.TryGetValue(authority, out pending!) || IsSpent(pending, out dropped))
            {
#pragma warning disable CA2000 // Disposed by the attempt when it ends, or by DisconnectAsync once abandoned.
                var attempt = new PendingAttempt(CancellationTokenSource.CreateLinkedTokenSource(_closing.Token));
#pragma warning restore CA2000
                _attempts[authority] = attempt;
                pending = BoundedAsync(authority, attempt);
                _sessions[authority] = pending;
                started = true;
            }
        }

        if (started)
        {
            Notify();
        }

        if (dropped is not null)
        {
            lock (_lock)
            {
                _usage.Remove(dropped);   // leases still out on it end as a lost connection
            }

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

    /// <summary>
    /// Retires a healthy connection that holds something only closing it releases (a file SSH.NET left open on the
    /// server after a refused write, docs/adr/0023 §5) and releases the caller's lease, in one step. It is handed out no
    /// more, at once, and closes when the last lease on it ends (docs/adr/0024 §5): files in flight on it finish.
    /// </summary>
    /// <returns>
    /// The close, when this release started it: alone on the connection, the next call finds the server's resources
    /// free. With other leases out, completed: their holders may be waiting for the caller (a copy's reader on the same
    /// server closes after its writer), so the space is free once they end.
    /// </returns>
    internal Task RetireAndRelease(SftpClient client, SessionUsage usage)
    {
        Task closed = Task.CompletedTask;
        lock (_lock)
        {
            Forget(client);
            usage.Retiring = true;
            usage.Count--;
            if (usage.Count == 0 && !usage.Closing)
            {
                StartClosing(client, usage);
                closed = usage.Closed.Task;
            }
        }

        Notify();   // after: no longer listed by the time anyone reads again
        return closed;
    }

    /// <summary>Under the lock: closes off the caller's time, and shutting down waits for it.</summary>
    private void StartClosing(SftpClient client, SessionUsage usage)
    {
        usage.Closing = true;
        _usage.Remove(client);
        _dropping.Add(Task.Run(() =>
        {
            Close(client);
            usage.Closed.TrySetResult();
        }));
    }

    /// <summary>Closing a stalled connection can itself wait for the timeout: not on the caller's time.</summary>
    private void Drop(SftpClient client) => _ = CloseIfCurrent(client);

    /// <summary>
    /// Stops handing out <paramref name="client"/> and starts closing it, in one step under the lock, so shutting down
    /// always waits for the close. Null when it was not a current connection (already dropped, or never kept).
    /// </summary>
    private Task? CloseIfCurrent(SftpClient client)
    {
        lock (_lock)
        {
            if (!Forget(client))
            {
                return null;
            }

            // Leases still out end as a lost connection: it was lost.
            SessionUsage usage = _usage.GetValueOrDefault(client) ?? new SessionUsage(0);
            StartClosing(client, usage);
            Notify();
            return usage.Closed.Task;
        }
    }

    private bool IsCurrent(VfsAuthority authority, SftpClient client) =>
        _sessions.TryGetValue(authority, out Task<ConnectResult>? attempt)
        && attempt.IsCompletedSuccessfully
        && attempt.Result.Value is Connected connected
        && ReferenceEquals(connected.Client, client);

    /// <returns>Whether <paramref name="client"/> was a current connection, now no longer handed out.</returns>
    private bool Forget(SftpClient client)
    {
        lock (_lock)
        {
            foreach ((VfsAuthority authority, Task<ConnectResult> attempt) in _sessions)
            {
                if (attempt.IsCompletedSuccessfully && attempt.Result.Value is Connected connected && ReferenceEquals(connected.Client, client))
                {
                    _sessions.Remove(authority);
                    return true;
                }
            }
        }

        return false;
    }

    public async ValueTask DisposeAsync()
    {
        Task<ConnectResult>[] sessions;
        Task[] dropping;
        lock (_lock)
        {
            if (_closed)
            {
                return;   // disposing twice is a no-op
            }

            _closed = true;
            sessions = [.. _sessions.Values];
            _sessions.Clear();
            _attempts.Clear();   // each disposes its own once the closing token stops it

            // Retired connections still waiting for their last lease: shutting down does not wait for leases.
            foreach ((object client, SessionUsage usage) in _usage.ToArray())
            {
                if (usage.Retiring && !usage.Closing)
                {
                    StartClosing((SftpClient)client, usage);
                }
            }

            dropping = [.. _dropping];
        }

        await Task.WhenAll(dropping).ConfigureAwait(false);

        // Stops attempts still connecting, and the questions they are waiting on.
        await _closing.CancelAsync().ConfigureAwait(false);

        // All at once: saying goodbye to a server that stopped answering waits about a second (docs/adr/0023 §3a).
        var closing = new Task[sessions.Length];
        for (int i = 0; i < sessions.Length; i++)
        {
            closing[i] = CloseWhenConnectedAsync(sessions[i]);
        }

        await Task.WhenAll(closing).ConfigureAwait(false);
        _closing.Dispose();
        Notify();
    }

    private static async Task CloseWhenConnectedAsync(Task<ConnectResult> session)
    {
        if (await session.ConfigureAwait(false) is { Value: Connected connected })
        {
            await Task.Run(() => Close(connected.Client)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Every accepted connection gets the same bounds, set here so no connector can forget them: a server that stops
    /// answering without closing the connection must end a call, not hang it.
    /// </summary>
    private async Task<ConnectResult> BoundedAsync(VfsAuthority authority, PendingAttempt attempt)
    {
        ConnectResult result;
        bool abandoned;
        try
        {
            result = await connect(authority, attempt.Cancel.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                abandoned = attempt.Abandoned;
                if (!abandoned && _attempts.TryGetValue(authority, out PendingAttempt? current) && ReferenceEquals(current, attempt))
                {
                    _attempts.Remove(authority);
                }
            }

            if (!abandoned)
            {
                attempt.Cancel.Dispose();
            }

            Notify();
        }

        if (result.Value is Connected connected)
        {
            if (abandoned)
            {
                // Disconnected while it was connecting, and it connected anyway: nobody will hand it out.
                await Task.Run(() => Close(connected.Client)).ConfigureAwait(false);
                return new Cancelled();
            }

            connected.Client.OperationTimeout = operationTimeout;
            connected.Client.KeepAliveInterval = KeepAlive;
            // A keep-alive that finds the connection dead: the list of sessions says so without waiting for a call.
            connected.Client.ErrorOccurred += (_, _) => Notify();
        }

        return result;
    }

    /// <summary>
    /// Says goodbye, then disposes, always: the server learns at once that the session ended instead of waiting for a
    /// timeout. Disposing alone also lets the plugin's context be collected in the unload test (docs/adr/0023 §3a).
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
        finally
        {
            client.Dispose();
        }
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

    /// <summary>An attempt still connecting, and who disposes its cancellation: the attempt, unless abandoned.</summary>
    private sealed class PendingAttempt(CancellationTokenSource cancel)
    {
        public CancellationTokenSource Cancel { get; } = cancel;

        /// <summary>Disconnected while connecting; changed only under the lock.</summary>
        public bool Abandoned { get; set; }
    }
}
