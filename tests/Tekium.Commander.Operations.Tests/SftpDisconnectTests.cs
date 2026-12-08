using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>Seeing and ending the sessions (docs/adr/0055): connecting, connected, and gone after disconnecting.</summary>
public sealed class SftpDisconnectTests(SftpServerFixture server) : IClassFixture<SftpServerFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DisconnectingWhileConnectingStopsTheAttemptAndTheNextCallStartsAnother()
    {
        var tokens = new List<CancellationToken>();
        var gate = new TaskCompletionSource<ConnectResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var sessions = new SftpSessions((_, cancellationToken) =>
        {
            tokens.Add(cancellationToken);
            return tokens.Count == 1 ? gate.Task.WaitAsync(cancellationToken).ContinueWith(
                t => t.IsCanceled ? new Cancelled() : t.Result, TaskScheduler.Default) : Task.FromResult<ConnectResult>(new ConnectRefused(default));
        });

        ValueTask<ConnectResult> waiting = sessions.GetAsync(Server("a"), Token);
        Assert.Equal([new RemoteSession(Server("a"), IsConnected: false)], sessions.Open);

        await sessions.DisconnectAsync(Server("a"), Token);

        Assert.True(tokens[0].IsCancellationRequested);
        Assert.IsType<Cancelled>((await waiting.AsTask().WaitAsync(Within, Token)).Value);
        Assert.Empty(sessions.Open);
        await sessions.GetAsync(Server("a"), Token);
        Assert.Equal(2, tokens.Count);
    }

    [Fact]
    public async Task DisconnectingClosesTheConnectionSaysSoAndTheNextCallConnectsAgain()
    {
        int attempts = 0;
        SftpConnector connector = server.Connector;
        await using var sessions = new SftpSessions((authority, closing) =>
        {
            Interlocked.Increment(ref attempts);
            return connector(authority, closing);
        });
        int changes = 0;
        sessions.Changed += (_, _) => Interlocked.Increment(ref changes);

        Assert.IsType<Connected>((await sessions.GetAsync(server.Authority, Token)).Value);
        Assert.Equal([new RemoteSession(server.Authority, IsConnected: true)], sessions.Open);
        await WaitFor(() => Volatile.Read(ref changes) > 0);
        int before = Volatile.Read(ref changes);

        await sessions.DisconnectAsync(server.Authority, Token).AsTask().WaitAsync(Within, Token);

        Assert.Empty(sessions.Open);
        await WaitFor(() => Volatile.Read(ref changes) > before);
        Assert.IsType<Connected>((await sessions.GetAsync(server.Authority, Token)).Value);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task DisconnectingForgetsThePasswordFirstAndNothingThereIsNoError()
    {
        var forgotten = new List<VfsAuthority>();
        await using var sessions = new SftpSessions((_, _) => Task.FromResult<ConnectResult>(new Cancelled()));
        var open = new SftpOpenSessions("sftp", sessions, authority =>
        {
            forgotten.Add(authority);
            return true;
        });

        await open.DisconnectAsync(Server("a"), Token);

        Assert.Equal([Server("a")], forgotten);
        Assert.Empty(open.Open);
        Assert.Equal("sftp", open.Scheme);
    }

    [Fact]
    public async Task AfterShuttingDownDisconnectingDoesNothing()
    {
        var sessions = new SftpSessions((_, _) => Task.FromResult<ConnectResult>(new Cancelled()));
        await sessions.DisposeAsync();

        await sessions.DisconnectAsync(Server("a"), Token);

        Assert.Empty(sessions.Open);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(Within);
        while (!condition())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private static VfsAuthority Server(string host) =>
        VfsAuthority.TryCreate("ana", host, 22, out VfsAuthority? authority) ? authority : throw new ArgumentException(host);
}
