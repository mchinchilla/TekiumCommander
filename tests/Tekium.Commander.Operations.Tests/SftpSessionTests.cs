using System.Diagnostics;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Sftp.Files;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>One connection per server, shared and replaced only between calls (docs/adr/0023).</summary>
public sealed class SftpSessionTests(SftpServerFixture server) : IClassFixture<SftpServerFixture>
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CallsThatArriveWhileConnectingShareTheAttempt()
    {
        var gate = new TaskCompletionSource<ConnectResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        await using var sessions = new SftpSessions((_, _) =>
        {
            Interlocked.Increment(ref attempts);
            return gate.Task;
        });

        ValueTask<ConnectResult> first = sessions.GetAsync(Server("a"), Token);
        ValueTask<ConnectResult> second = sessions.GetAsync(Server("a"), Token);
        ValueTask<ConnectResult> other = sessions.GetAsync(Server("b"), Token);
        gate.SetResult(new ConnectRefused(UnavailableReason.AuthenticationFailed));

        Assert.IsType<ConnectRefused>((await first.AsTask().WaitAsync(Within, Token)).Value);
        Assert.IsType<ConnectRefused>((await second.AsTask().WaitAsync(Within, Token)).Value);
        Assert.IsType<ConnectRefused>((await other.AsTask().WaitAsync(Within, Token)).Value);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task AFailedAttemptIsNotKept()
    {
        int attempts = 0;
        await using var sessions = new SftpSessions((_, _) =>
        {
            Interlocked.Increment(ref attempts);
            return Task.FromResult<ConnectResult>(new ConnectRefused(UnavailableReason.Unreachable));
        });

        await sessions.GetAsync(Server("a"), Token);
        await sessions.GetAsync(Server("a"), Token);

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task ACallerThatGivesUpLeavesTheAttemptToTheOthers()
    {
        var gate = new TaskCompletionSource<ConnectResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        await using var sessions = new SftpSessions((_, closing) =>
        {
            seen = closing;
            return gate.Task;
        });
        using var impatient = new CancellationTokenSource();

        ValueTask<ConnectResult> leaving = sessions.GetAsync(Server("a"), impatient.Token);
        ValueTask<ConnectResult> staying = sessions.GetAsync(Server("a"), Token);
        await impatient.CancelAsync();

        // The attempt ends before any assertion: a failing one must not leave the sessions waiting on it forever.
        gate.SetResult(new ConnectRefused(UnavailableReason.HostKeyDeclined));
        Assert.IsType<Cancelled>((await leaving.AsTask().WaitAsync(Within, Token)).Value);
        Assert.IsType<ConnectRefused>((await staying.AsTask().WaitAsync(Within, Token)).Value);
        Assert.False(seen.IsCancellationRequested);
    }

    [Fact]
    public async Task ShuttingDownStopsAnAttemptStillConnecting()
    {
        var sessions = new SftpSessions(async (_, closing) =>
        {
            await Task.Delay(Timeout.Infinite, closing).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return new Cancelled();
        });
        ValueTask<ConnectResult> waiting = sessions.GetAsync(Server("a"), Token);

        await sessions.DisposeAsync().AsTask().WaitAsync(Within, Token);

        Assert.IsType<Cancelled>((await waiting.AsTask().WaitAsync(Within, Token)).Value);
        Assert.IsType<Cancelled>((await sessions.GetAsync(Server("a"), Token)).Value);
    }

    [Fact]
    public async Task AListingRunsWhileACopyWritesOnTheSameConnection()
    {
        int attempts = 0;
        SftpConnector connector = server.Connector;
        await using var sessions = new SftpSessions((authority, closing) =>
        {
            Interlocked.Increment(ref attempts);
            return connector(authority, closing);
        });
        var provider = new SftpFileSystem(sessions);
        VfsPath home = At(server.Authority, SshTestServer.Home);
        VfsPath file = At(server.Authority, SshTestServer.Home + "/" + Guid.NewGuid().ToString("N"));

        IWriteHandle writer = Assert.IsType<FileCreated>((await provider.CreateFileAsync(file, Token)).Value).Handle;
        await using (writer)
        {
            byte[] chunk = new byte[256 * 1024];
            Assert.IsType<Written>((await writer.WriteAsync(chunk, Token)).Value);

            using DirectoryListing listing = Assert.IsType<Listed>((await provider.ListAsync(home, Token)).Value).Listing;

            Assert.IsType<Written>((await writer.WriteAsync(chunk, Token)).Value);
            Assert.True(listing.Count > 0);
        }

        Assert.Equal(1, attempts);
        Assert.Equal(512 * 1024, Assert.IsType<Found>((await provider.StatAsync(file, Token)).Value).Entry.Size);
    }

    [Fact]
    public async Task ALostConnectionEndsACopyPromptlyAndTheNextCallReconnects()
    {
        using var doomed = SftpServerFixture.StartAnother();
        await using var sessions = new SftpSessions(SftpServerFixture.For(doomed));
        var provider = new SftpFileSystem(sessions);
        VfsPath target = At(SftpServerFixture.AuthorityOf(doomed), SshTestServer.Home + "/big.bin");
        string source = Path.Combine(Path.GetTempPath(), "tekium-sftp-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllBytesAsync(source, new byte[64 * 1024 * 1024], Token);
        try
        {
            var local = new Tekium.Commander.FileSystem.LocalFileSystemProvider(Tekium.Commander.FileSystem.DirectoryReaders.ForCurrentOs());
            var progress = new KillAfterFirstChunk(doomed);
            var clock = Stopwatch.StartNew();

            CopyFileResult copied = await StreamedCopy.CopyAsync(local, VfsPath.Local(source), provider, target, progress, Token).AsTask().WaitAsync(Within, Token);

            Assert.Equal(new Unavailable(target, UnavailableReason.ConnectionLost), copied.Value);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
            Assert.Equal(new Unavailable(target, UnavailableReason.Unreachable), (await provider.StatAsync(target, Token)).Value);
        }
        finally
        {
            File.Delete(source);
        }
    }

    [Fact]
    public async Task TenThousandEntriesAreListed()
    {
        string folder = SshTestServer.Home + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("sh", "-c", $"mkdir {folder} && cd {folder} && seq 10000 | xargs touch");
        await using var sessions = new SftpSessions(server.Connector);
        var provider = new SftpFileSystem(sessions);
        await provider.StatAsync(At(server.Authority, folder), Token);   // connected before the clock starts

        var clock = Stopwatch.StartNew();
        using DirectoryListing listing = Assert.IsType<Listed>((await provider.ListAsync(At(server.Authority, folder), Token)).Value).Listing;
        clock.Stop();

        Assert.Equal(10_000, listing.Count);
        TestContext.Current.SendDiagnosticMessage($"10,000 entries over SFTP on loopback: {clock.Elapsed.TotalMilliseconds:F1} ms");
    }

    private static VfsAuthority Server(string host) =>
        VfsAuthority.TryCreate("u", host, 22, out VfsAuthority? authority) ? authority : throw new InvalidOperationException();

    private static VfsPath At(VfsAuthority authority, string path) => new("sftp", path) { Authority = authority };

    private sealed class KillAfterFirstChunk(SshTestServer doomed) : ICopyProgress
    {
        private bool _killed;

        public void Advance(long bytes)
        {
            if (!_killed)
            {
                _killed = true;
                doomed.Kill();
            }
        }
    }
}
