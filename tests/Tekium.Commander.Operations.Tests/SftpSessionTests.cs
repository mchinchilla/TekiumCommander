using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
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
            var source = new EntrySnapshot(file, FileEntryKind.File, FileEntryAttributes.None, 2 * chunk.Length, DateTime.UtcNow.Ticks, 0b110_100_100, null);
            Assert.IsType<Committed>((await writer.CommitAsync(source, Token)).Value);
        }

        Assert.Equal(1, attempts);
        Assert.Equal(512 * 1024, Assert.IsType<Found>((await provider.StatAsync(file, Token)).Value).Entry.Size);
    }

    [Fact]
    public async Task ALostConnectionEndsACopyPromptlyAndTheNextCallReconnects()
    {
        using var doomed = await SftpServerFixture.StartAnotherAsync();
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
    public async Task AServerThatStopsAnsweringEndsACopyWithinTheBound()
    {
        using var frozen = await SftpServerFixture.StartAnotherAsync();
        int attempts = 0;
        var outcomes = new ConcurrentQueue<string>();
        SftpConnector connector = SftpServerFixture.For(frozen, outcomes);
        await using var sessions = new SftpSessions(
            (authority, closing) =>
            {
                Interlocked.Increment(ref attempts);
                return connector(authority, closing);
            },
            TimeSpan.FromSeconds(3));
        var provider = new SftpFileSystem(sessions);
        VfsPath target = At(SftpServerFixture.AuthorityOf(frozen), SshTestServer.Home + "/big.bin");
        string source = Path.Combine(Path.GetTempPath(), "tekium-sftp-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllBytesAsync(source, new byte[64 * 1024 * 1024], Token);
        try
        {
            // Connected first, while the server still answers: the copy runs on that connection. On a loaded runner the
            // first connect once failed (Unreachable, before any pause), and the copy's own assert could not say why.
            StatResult home = await provider.StatAsync(At(SftpServerFixture.AuthorityOf(frozen), SshTestServer.Home), Token);
            Assert.True(home.Value is Found, $"the first connect failed: {home.Value}; {string.Join("; ", outcomes)}{Environment.NewLine}{frozen.SshdLog()}");

            var local = new Tekium.Commander.FileSystem.LocalFileSystemProvider(Tekium.Commander.FileSystem.DirectoryReaders.ForCurrentOs());
            // From the moment the server is frozen: the copy before it and the docker CLI itself are not the bound.
            var clock = new Stopwatch();

            CopyFileResult copied = await StreamedCopy.CopyAsync(local, VfsPath.Local(source), provider, target, new Once(() => { frozen.Pause(); clock.Start(); }), Token).AsTask().WaitAsync(Within, Token);

            var lost = new Unavailable(target, UnavailableReason.ConnectionLost);
            Assert.True(lost.Equals(copied.Value), $"expected {lost}, got {copied.Value}; {string.Join("; ", outcomes)}");
            TestContext.Current.SendDiagnosticMessage($"stalled copy ended {clock.Elapsed.TotalSeconds:F1} s after the pause; {string.Join("; ", outcomes)}");
            // The write times out (3 s) and the connection is dropped. The cleanup's delete then connects again, bounded
            // by the connector's own timeout (10 s here). 13.3 s alone; 5 s of slack for a loaded machine running the
            // whole suite. Whether the connection was dropped is checked below, not by time.
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(18), $"took {clock.Elapsed}");

            // The timed-out connection was dropped, not kept: the cleanup that followed had to connect again.
            Assert.True(attempts == 2, $"{attempts} connects: {string.Join("; ", outcomes)}");

            // Nothing under the real name: what was written stays in a hidden temporary file, never a truncated copy.
            frozen.Unpause();
            Assert.DoesNotContain("big.bin", frozen.Exec("ls", "-a", SshTestServer.Home), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(source);
        }
    }

    [Fact]
    public async Task CancellingDuringAStallEndsTheCallAtOnce()
    {
        using var frozen = await SftpServerFixture.StartAnotherAsync();
        await using var sessions = new SftpSessions(SftpServerFixture.For(frozen));
        var provider = new SftpFileSystem(sessions);
        VfsPath home = At(SftpServerFixture.AuthorityOf(frozen), SshTestServer.Home);
        await provider.StatAsync(home, Token);   // connected while the server still answers
        frozen.Pause();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var clock = Stopwatch.StartNew();

        ListResult listed = await provider.ListAsync(home, cancel.Token).AsTask().WaitAsync(Within, Token);

        Assert.IsType<Cancelled>(listed.Value);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
    }

    /// <summary>
    /// Shutting down says goodbye to every server first (<c>Disconnect</c>): one that stopped answering must not hold
    /// the app's exit or a plugin's unloading.
    /// </summary>
    [Fact]
    public async Task ShuttingDownWithAFrozenServerEndsPromptly()
    {
        using var frozen = await SftpServerFixture.StartAnotherAsync();
        // Disposed below, where it is measured; the using only covers a failure before it (disposing twice is a no-op).
        await using var sessions = new SftpSessions(SftpServerFixture.For(frozen));
        var provider = new SftpFileSystem(sessions);
        await provider.StatAsync(At(SftpServerFixture.AuthorityOf(frozen), SshTestServer.Home), Token);
        frozen.Pause();
        var clock = Stopwatch.StartNew();

        await sessions.DisposeAsync().AsTask().WaitAsync(Within, Token);

        frozen.Unpause();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
        TestContext.Current.SendDiagnosticMessage($"shutdown with a frozen server took {clock.Elapsed.TotalMilliseconds:F0} ms");
    }

    /// <summary>
    /// SSH.NET reports a dropped connection with different exceptions depending on where it lands. Each phase is cut
    /// at a few moments; any exception the plugin does not expect would escape here instead of a result.
    /// </summary>
    [Theory]
    [InlineData("list", 0)]
    [InlineData("list", 5)]
    [InlineData("list", 30)]
    [InlineData("links", 0)]
    [InlineData("links", 30)]
    [InlineData("links", 150)]
    [InlineData("read", 0)]
    [InlineData("read", 20)]
    [InlineData("write", 0)]
    [InlineData("write", 20)]
    public async Task ADropAtAnyMomentIsAResultNeverAnException(string phase, int afterMilliseconds)
    {
        using var doomed = await SftpServerFixture.StartAnotherAsync();
        doomed.Exec("sh", "-c", phase == "links"
            ? "cd /home/tester && mkdir -p links && cd links && seq 3000 | sed 's|.*|ln -s ../links l&|' | sh"
            : "cd /home/tester && mkdir -p many && cd many && seq 20000 | xargs touch && head -c 33554432 /dev/zero > ../big.bin");
        await using var sessions = new SftpSessions(SftpServerFixture.For(doomed), TimeSpan.FromSeconds(5));
        var provider = new SftpFileSystem(sessions);
        VfsAuthority authority = SftpServerFixture.AuthorityOf(doomed);
        await provider.StatAsync(At(authority, SshTestServer.Home), Token);   // connected first

        Task<string> work = phase switch
        {
            "list" => ListAsync(provider, At(authority, SshTestServer.Home + "/many")),
            "links" => ListAsync(provider, At(authority, SshTestServer.Home + "/links")),
            "read" => ReadAllAsync(provider, At(authority, SshTestServer.Home + "/big.bin")),
            _ => WriteAllAsync(provider, At(authority, SshTestServer.Home + "/up.bin")),
        };
        await Task.Delay(afterMilliseconds, Token);
        doomed.Kill();

        string outcome = await work.WaitAsync(Within, Token);
        TestContext.Current.SendDiagnosticMessage($"drop during {phase} after {afterMilliseconds} ms: {outcome}");
        Assert.Contains(outcome, (string[])["Listed", "Read", "Committed", "Unavailable:ConnectionLost"]);
    }

    private static async Task<string> ListAsync(SftpFileSystem provider, VfsPath path)
    {
        ListResult listed = await provider.ListAsync(path, Token);
        if (listed.Value is Listed done)
        {
            done.Listing.Dispose();
        }

        return Describe(listed.Value);
    }

    private static async Task<string> ReadAllAsync(SftpFileSystem provider, VfsPath path)
    {
        OpenReadResult opened = await provider.OpenReadAsync(path, Token);
        if (opened.Value is not Opened { Handle: var reader })
        {
            return Describe(opened.Value);
        }

        await using (reader)
        {
            byte[] buffer = new byte[256 * 1024];
            while (true)
            {
                ReadResult read = await reader.ReadAsync(buffer, Token);
                if (read.Value is not BytesRead bytes)
                {
                    return Describe(read.Value);
                }

                if (bytes.Count == 0)
                {
                    return "Read";
                }
            }
        }
    }

    private static async Task<string> WriteAllAsync(SftpFileSystem provider, VfsPath path)
    {
        CreateFileResult created = await provider.CreateFileAsync(path, Token);
        if (created.Value is not FileCreated { Handle: var writer })
        {
            return Describe(created.Value);
        }

        await using (writer)
        {
            byte[] buffer = new byte[256 * 1024];
            for (int i = 0; i < 128; i++)
            {
                WriteResult written = await writer.WriteAsync(buffer, Token);
                if (written.Value is not Written)
                {
                    return Describe(written.Value);
                }
            }

            var source = new EntrySnapshot(path, FileEntryKind.File, FileEntryAttributes.None, 128L * buffer.Length, DateTime.UtcNow.Ticks, null, null);
            return Describe((await writer.CommitAsync(source, Token)).Value);
        }
    }

    private static string Describe(object? value) => value switch
    {
        Unavailable unavailable => "Unavailable:" + unavailable.Reason,
        null => "null",
        _ => value.GetType().Name,
    };

    /// <summary>
    /// Writes stay in flight instead of waiting a round trip each (docs/adr/0023 §5). 4 MB is 128 blocks of 32 KB: at
    /// +100 ms a round trip, one write at a time takes at least 12.8 s; with writes in flight it takes about a second.
    /// </summary>
    [Fact]
    public async Task AnUploadDoesNotWaitARoundTripPerBlock()
    {
        using var slow = await SftpServerFixture.StartShapeableAsync();
        await using var sessions = new SftpSessions(SftpServerFixture.For(slow));
        var provider = new SftpFileSystem(sessions);
        VfsPath file = At(SftpServerFixture.AuthorityOf(slow), SshTestServer.Home + "/up.bin");
        await provider.StatAsync(At(SftpServerFixture.AuthorityOf(slow), SshTestServer.Home), Token);   // connected first
        slow.AddLatency(100);
        var clock = Stopwatch.StartNew();

        Assert.Equal("Committed", await WriteAsync(provider, file, Chunks(4 << 20, 256 * 1024)).WaitAsync(Within, Token));

        TestContext.Current.SendDiagnosticMessage($"4 MB at +100 ms took {clock.Elapsed.TotalSeconds:F1} s");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"took {clock.Elapsed}");
        Assert.Equal((4 << 20).ToString(System.Globalization.CultureInfo.InvariantCulture), slow.Exec("stat", "-c", "%s", SshTestServer.Home + "/up.bin").Trim());
    }

    /// <summary>
    /// Whether each link leads to a folder is asked of the server for many links at once (docs/adr/0023 §7). 200 links
    /// at +100 ms a round trip, two requests each, one at a time, take at least 40 s.
    /// </summary>
    [Fact]
    public async Task ManyLinksAreResolvedTogether()
    {
        using var slow = await SftpServerFixture.StartShapeableAsync();
        slow.Exec("sh", "-c", $"cd {SshTestServer.Home} && mkdir d links && touch f && cd links && for i in $(seq 0 199); do case $((i % 3)) in 0) ln -s ../d l$i;; 1) ln -s ../f l$i;; 2) ln -s ../none l$i;; esac; done");
        await using var sessions = new SftpSessions(SftpServerFixture.For(slow));
        var provider = new SftpFileSystem(sessions);
        VfsPath links = At(SftpServerFixture.AuthorityOf(slow), SshTestServer.Home + "/links");
        await provider.StatAsync(At(SftpServerFixture.AuthorityOf(slow), SshTestServer.Home), Token);   // connected first
        slow.AddLatency(100);
        var clock = Stopwatch.StartNew();

        using DirectoryListing listing = Assert.IsType<Listed>((await provider.ListAsync(links, Token).AsTask().WaitAsync(Within, Token)).Value).Listing;

        TestContext.Current.SendDiagnosticMessage($"200 links at +100 ms listed in {clock.Elapsed.TotalSeconds:F1} s");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"took {clock.Elapsed}");
        Assert.Equal(200, listing.Count);
        for (int i = 0; i < listing.Count; i++)
        {
            FileEntry entry = listing[i];
            int number = int.Parse(listing.GetName(i)[1..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(FileEntryKind.SymbolicLink, entry.Kind);
            Assert.Equal(number % 3 == 0, entry.IsDirectory);
        }
    }

    /// <summary>
    /// A server that stops answering while links are being resolved: the probes waiting together time out together,
    /// once, and the listing ends as a lost connection within the bound, not one timeout per probe.
    /// </summary>
    [Fact]
    public async Task AServerThatStopsAnsweringEndsAListingOfLinksWithinTheBound()
    {
        using var frozen = await SftpServerFixture.StartShapeableAsync();
        frozen.Exec("sh", "-c", $"cd {SshTestServer.Home} && mkdir links && cd links && seq 3000 | sed 's|.*|ln -s ../links l&|' | sh");
        await using var sessions = new SftpSessions(SftpServerFixture.For(frozen), TimeSpan.FromSeconds(3));
        var provider = new SftpFileSystem(sessions);
        VfsAuthority authority = SftpServerFixture.AuthorityOf(frozen);
        await provider.StatAsync(At(authority, SshTestServer.Home), Token);   // connected first
        frozen.AddLatency(50);   // 3 000 links take a few seconds: the pause lands among the probes

        Task<ListResult> listing = provider.ListAsync(At(authority, SshTestServer.Home + "/links"), Token).AsTask();
        await Task.Delay(1500, Token);
        var clock = Stopwatch.StartNew();
        frozen.Pause();

        ListResult listed = await listing.WaitAsync(Within, Token);

        frozen.Unpause();
        TestContext.Current.SendDiagnosticMessage($"listing of links ended {clock.Elapsed.TotalSeconds:F1} s after the pause");
        Assert.Equal(new Unavailable(At(authority, SshTestServer.Home + "/links"), UnavailableReason.ConnectionLost), listed.Value);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"took {clock.Elapsed}");
    }

    /// <summary>Uneven chunks across many blocks, written ahead of the server's answers, arrive whole and in order.</summary>
    [Fact]
    public async Task AnUploadArrivesWholeAndInOrder()
    {
        await using var sessions = new SftpSessions(server.Connector);
        var provider = new SftpFileSystem(sessions);
        string name = SshTestServer.Home + "/" + Guid.NewGuid().ToString("N");
        byte[] content = new byte[(3 << 20) + 12_345];
        System.Security.Cryptography.RandomNumberGenerator.Fill(content);
        List<ReadOnlyMemory<byte>> chunks = [];
        for (int at = 0, size = 1; at < content.Length; at += size, size = size * 7 % 200_003 + 1)
        {
            chunks.Add(content.AsMemory(at, Math.Min(size, content.Length - at)));
        }

        Assert.Equal("Committed", await WriteAsync(provider, At(server.Authority, name), chunks));

        string expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content));
        Assert.StartsWith(expected, server.Server.Exec("sha256sum", name), StringComparison.Ordinal);
    }

    /// <summary>
    /// A full disk fails each write the server answers: a failure of this file, reported promptly, not a lost
    /// connection; and the temporary file is gone, its space free for the next copy.
    /// </summary>
    [Fact]
    public async Task AFullDiskIsAFailureNotALostConnection()
    {
        await using var sessions = new SftpSessions(server.Connector);
        var provider = new SftpFileSystem(sessions);
        string folder = SshTestServer.SmallFileSystem + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("mkdir", folder);
        var clock = Stopwatch.StartNew();

        string outcome = await WriteAsync(provider, At(server.Authority, folder + "/big.bin"), Chunks(4 << 20, 256 * 1024)).WaitAsync(Within, Token);

        Assert.Equal("Failed", outcome);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal("", server.Server.Exec("ls", "-A", folder));
        Assert.Equal("Committed", await WriteAsync(provider, At(server.Authority, folder + "/after.bin"), Chunks(512 * 1024, 64 * 1024)));
        server.Server.Exec("rm", "-rf", folder);   // the small disk is shared by the tests on this server
    }

    /// <summary>
    /// A full disk retires the connection to free the refused file's space, but not under the files beside it
    /// (docs/adr/0024 §5): uploads written before the disk filled still commit on it, the refused file does not wait
    /// for them, and its space is free once they end.
    /// </summary>
    [Fact]
    public async Task AFullDiskLetsTheUploadsBesideItFinish()
    {
        await using var sessions = new SftpSessions(server.Connector);
        var provider = new SftpFileSystem(sessions);
        string folder = SshTestServer.SmallFileSystem + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("mkdir", folder);
        var beside = new List<(VfsPath Path, IWriteHandle Writer)>();
        for (int i = 0; i < 3; i++)
        {
            VfsPath path = At(server.Authority, folder + "/small" + i.ToString(CultureInfo.InvariantCulture));
            IWriteHandle writer = Assert.IsType<FileCreated>((await provider.CreateFileAsync(path, Token)).Value).Handle;
            Assert.IsType<Written>((await writer.WriteAsync(new byte[64 * 1024], Token)).Value);
            beside.Add((path, writer));
        }

        try
        {
            // Every small upload is on the server before the big one fills the disk: committing needs no more space.
            var waiting = Stopwatch.StartNew();
            while (server.Server.Exec("sh", "-c", $"cat {folder}/.tekium-* | wc -c").Trim() != (3 * 64 * 1024).ToString(CultureInfo.InvariantCulture))
            {
                Assert.True(waiting.Elapsed < Within, "The small uploads never reached the server.");
                await Task.Delay(50, Token);
            }

            VfsPath big = At(server.Authority, folder + "/big.bin");
            IWriteHandle bigWriter = Assert.IsType<FileCreated>((await provider.CreateFileAsync(big, Token)).Value).Handle;
            string bigOutcome = "";
            foreach (ReadOnlyMemory<byte> chunk in Chunks(4 << 20, 256 * 1024))
            {
                if ((await bigWriter.WriteAsync(chunk, Token)).Value is not Written and var failure)
                {
                    bigOutcome = Describe(failure);
                    break;
                }
            }

            if (bigOutcome.Length == 0)
            {
                bigOutcome = Describe((await bigWriter.CommitAsync(Snapshot(big, 4 << 20), Token)).Value);
            }

            Assert.Equal("Failed", bigOutcome);
            await bigWriter.DisposeAsync().AsTask().WaitAsync(Within, Token);   // retires the connection, not waiting for the files beside

            foreach ((VfsPath path, IWriteHandle writer) in beside)
            {
                Assert.Equal("Committed", Describe((await writer.CommitAsync(Snapshot(path, 64 * 1024), Token)).Value));
            }

            foreach ((VfsPath _, IWriteHandle writer) in beside)
            {
                await writer.DisposeAsync();
            }

            beside.Clear();
            var freeing = Stopwatch.StartNew();
            while (int.Parse(server.Server.Exec("sh", "-c", $"df -k {folder} | tail -1 | awk '{{print $4}}'").Trim(), CultureInfo.InvariantCulture) < 600)
            {
                Assert.True(freeing.Elapsed < Within, "The refused file's space was never freed.");
                await Task.Delay(50, Token);
            }

            Assert.Equal(["small0", "small1", "small2"], server.Server.Exec("ls", "-A", folder).Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal("Committed", await WriteAsync(provider, At(server.Authority, folder + "/after.bin"), Chunks(512 * 1024, 64 * 1024)));
        }
        finally
        {
            foreach ((VfsPath _, IWriteHandle writer) in beside)
            {
                await writer.DisposeAsync();
            }

            server.Server.Exec("rm", "-rf", folder);   // the small disk is shared by the tests on this server
        }
    }

    /// <summary>
    /// Uploads at once on one connection share its budget (docs/adr/0024 §6): sent and unacknowledged, together, never
    /// above what one upload alone may have out.
    /// </summary>
    [Fact]
    public async Task UploadsAtOnceShareOneBudget()
    {
        await using var sessions = new SftpSessions(server.Connector);
        var provider = new SftpFileSystem(sessions);
        string folder = SshTestServer.Home + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("mkdir", folder);

        string[] outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            WriteAsync(provider, At(server.Authority, folder + "/f" + i.ToString(CultureInfo.InvariantCulture)), Chunks(8 << 20, 256 * 1024)))).WaitAsync(Within, Token);

        Assert.All(outcomes, o => Assert.Equal("Committed", o));
        (SessionLease? lease, _) = await sessions.LeaseAsync(server.Authority, Token);
        using (lease)
        {
            long peak = Assert.IsType<SessionLease>(lease).Budget.Peak;
            TestContext.Current.SendDiagnosticMessage($"most in flight on the connection: {peak / 1024} KB");
            Assert.InRange(peak, UploadSource.MaxInFlight / 2, UploadSource.MaxInFlight);
        }
    }

    /// <summary>
    /// A server that stops answering ends every upload in flight, also those waiting for budget with nothing of their
    /// own out: the ones holding it end by their barriers and give it back.
    /// </summary>
    [Fact]
    public async Task AServerThatStopsAnsweringEndsUploadsAtOnceWithinTheBound()
    {
        using var frozen = await SftpServerFixture.StartAnotherAsync();
        await using var sessions = new SftpSessions(SftpServerFixture.For(frozen), TimeSpan.FromSeconds(3));
        var provider = new SftpFileSystem(sessions);
        VfsAuthority authority = SftpServerFixture.AuthorityOf(frozen);
        await provider.StatAsync(At(authority, SshTestServer.Home), Token);   // connected first
        var clock = Stopwatch.StartNew();

        Task<string>[] uploads = [.. Enumerable.Range(0, 4).Select(i =>
            WriteAsync(provider, At(authority, SshTestServer.Home + "/f" + i.ToString(CultureInfo.InvariantCulture)), Chunks(64 << 20, 256 * 1024)))];
        await Task.Delay(300, Token);
        frozen.Pause();
        string[] outcomes = await Task.WhenAll(uploads).WaitAsync(Within, Token);

        TestContext.Current.SendDiagnosticMessage($"stalled uploads ended after {clock.Elapsed.TotalSeconds:F1} s: {string.Join(", ", outcomes)}");
        Assert.All(outcomes, o => Assert.Equal("Unavailable:ConnectionLost", o));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
    }

    private static EntrySnapshot Snapshot(VfsPath path, long length) =>
        new(path, FileEntryKind.File, FileEntryAttributes.None, length, DateTime.UtcNow.Ticks, null, null);

    private static List<ReadOnlyMemory<byte>> Chunks(int total, int size)
    {
        byte[] chunk = new byte[size];
        List<ReadOnlyMemory<byte>> chunks = [];
        for (int at = 0; at < total; at += size)
        {
            chunks.Add(chunk.AsMemory(0, Math.Min(size, total - at)));
        }

        return chunks;
    }

    /// <summary>Creates, writes and commits; the first result that is not a success, by its case's name.</summary>
    private static async Task<string> WriteAsync(SftpFileSystem provider, VfsPath path, List<ReadOnlyMemory<byte>> chunks)
    {
        CreateFileResult created = await provider.CreateFileAsync(path, Token);
        if (created.Value is not FileCreated { Handle: var writer })
        {
            return Describe(created.Value);
        }

        await using (writer)
        {
            long total = 0;
            foreach (ReadOnlyMemory<byte> chunk in chunks)
            {
                WriteResult written = await writer.WriteAsync(chunk, Token);
                if (written.Value is not Written)
                {
                    return Describe(written.Value);
                }

                total += chunk.Length;
            }

            var source = new EntrySnapshot(path, FileEntryKind.File, FileEntryAttributes.None, total, DateTime.UtcNow.Ticks, null, null);
            return Describe((await writer.CommitAsync(source, Token)).Value);
        }
    }

    [Fact]
    public async Task AWriteNeverCommittedLeavesNothing()
    {
        await using var sessions = new SftpSessions(server.Connector);
        var provider = new SftpFileSystem(sessions);
        string folder = SshTestServer.Home + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("mkdir", folder);
        VfsPath file = At(server.Authority, folder + "/a.bin");

        IWriteHandle writer = Assert.IsType<FileCreated>((await provider.CreateFileAsync(file, Token)).Value).Handle;
        await using (writer)
        {
            Assert.IsType<Written>((await writer.WriteAsync(new byte[1000], Token)).Value);
            Assert.IsType<NotFound>((await provider.StatAsync(file, Token)).Value);   // not under its name until committed
        }

        Assert.Equal("", server.Server.Exec("sh", "-c", $"ls -A {folder}"));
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

    private sealed class Once(Action action) : ICopyProgress
    {
        private bool _done;

        public void Advance(long bytes)
        {
            if (!_done)
            {
                _done = true;
                action();
            }
        }
    }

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
