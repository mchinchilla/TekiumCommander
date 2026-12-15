using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Sftp.Files;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// The engine between the real disk and a real OpenSSH server (docs/adr/0023): what the contract suite cannot show,
/// whole operations and their undo, with SFTP's whole-second times and no file identity.
/// </summary>
public sealed class SftpEngineTests(SftpServerFixture server) : IClassFixture<SftpServerFixture>, IAsyncLifetime
{
    // Sub-second on purpose: the server keeps whole seconds, and undo must not take that for a change.
    private static readonly DateTime Old = new(2020, 1, 1, 0, 0, 0, 250, DateTimeKind.Utc);

    private readonly TemporaryFolder _local = new();
    private readonly string _remote = SshTestServer.Home + "/" + Guid.NewGuid().ToString("N");
    private SftpSessions? _sessions;
    private Engine? _engine;

    private Engine Run => _engine ?? throw new InvalidOperationException();

    public async ValueTask InitializeAsync()
    {
        _sessions = new SftpSessions(server.Connector);
        _engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), new SftpFileSystem(_sessions));
        server.Server.Exec("mkdir", _remote);
        await Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _local.Dispose();
        if (_sessions is not null)
        {
            await _sessions.DisposeAsync();
        }
    }

    [Fact]
    public async Task UploadThenUndoLeavesTheServerAsItWas()
    {
        Write("src/a.txt", "a");
        Write("src/sub/b.txt", "b");

        OperationReport copy = await Run.RunAsync(new CopyRequest([Local("src")], Remote("")));

        Assert.Empty(copy.Failed);
        Assert.Equal(["src", "src/a.txt", "src/sub", "src/sub/b.txt"], RemoteTree());
        Assert.Equal("b", server.Server.Exec("cat", _remote + "/src/sub/b.txt"));

        OperationReport undo = await Run.RunAsync(new UndoRequest(copy.Journal));

        Assert.Empty(undo.Failed);
        Assert.Empty(undo.Skipped);
        Assert.Empty(RemoteTree());
    }

    [Fact]
    public async Task DownloadKeepsContentAndTimeToTheSecond()
    {
        Write("src/a.txt", "content");
        await Run.RunAsync(new CopyRequest([Local("src")], Remote("")));
        Directory.CreateDirectory(_local.Combine("back"));

        OperationReport download = await Run.RunAsync(new CopyRequest([Remote("src")], Local("back")));

        Assert.Empty(download.Failed);
        Assert.Equal("content", await File.ReadAllTextAsync(_local.Combine("back/src/a.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(Old.AddMilliseconds(-250), File.GetLastWriteTimeUtc(_local.Combine("back/src/a.txt")));
    }

    [Fact]
    public async Task MovingWithinTheServerRenamesAndUndoPutsItBack()
    {
        Write("src/a.txt", "a");
        await Run.RunAsync(new CopyRequest([Local("src")], Remote("")));
        server.Server.Exec("mkdir", _remote + "/dst");

        OperationReport move = await Run.RunAsync(new MoveRequest([Remote("src")], Remote("dst")));

        Assert.Empty(move.Failed);
        Assert.Equal(["dst", "dst/src", "dst/src/a.txt"], RemoteTree());

        OperationReport undo = await Run.RunAsync(new UndoRequest(move.Journal));

        Assert.Empty(undo.Failed);
        Assert.Equal(["dst", "src", "src/a.txt"], RemoteTree());
    }

    [Fact]
    public async Task MovingToAnotherFileSystemOnTheServerCopiesAndUndoes()
    {
        // The rename is refused across file systems; the plugin can only guess "cross-device" from SFTP's bare
        // "failure", and the engine then copies and deletes.
        Write("src/a.txt", "a");
        Write("src/sub/b.txt", "b");
        await Run.RunAsync(new CopyRequest([Local("src")], Remote("")));
        string far = SshTestServer.OtherFileSystem + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("mkdir", far);
        VfsPath farPath = new("sftp", far) { Authority = server.Authority };

        OperationReport move = await Run.RunAsync(new MoveRequest([Remote("src")], farPath));

        Assert.Empty(move.Failed);
        Assert.Empty(RemoteTree());
        Assert.Equal("b", server.Server.Exec("cat", far + "/src/sub/b.txt"));

        OperationReport undo = await Run.RunAsync(new UndoRequest(move.Journal));

        Assert.Empty(undo.Failed);
        Assert.Equal(["src", "src/a.txt", "src/sub", "src/sub/b.txt"], RemoteTree());
        Assert.Equal("", server.Server.Exec("ls", "-A", far));
    }

    [Fact]
    public async Task OverwritingOnTheServerReplacesTheContent()
    {
        Write("src/a.txt", "new");
        server.Server.Exec("sh", "-c", $"echo -n old > {_remote}/a.txt");
        Run.Observer.Answer(ConflictAction.Overwrite);

        OperationReport copy = await Run.RunAsync(new CopyRequest([Local("src/a.txt")], Remote("")));

        Assert.Empty(copy.Failed);
        Assert.Single(Run.Observer.Asked);
        Assert.Equal("new", server.Server.Exec("cat", _remote + "/a.txt"));
        Assert.DoesNotContain(RemoteTree(), p => p.Contains(".tekium-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeletingAFolderOnTheServerTakesItWhole()
    {
        server.Server.Exec("sh", "-c", $"mkdir -p {_remote}/d/e && touch {_remote}/d/a {_remote}/d/e/b && ln -s /etc {_remote}/d/link");

        OperationReport delete = await Run.RunAsync(new DeleteRequest([Remote("d")], Permanent: true));

        Assert.Empty(delete.Failed);
        Assert.Empty(RemoteTree());
        Assert.Contains("passwd", server.Server.Exec("ls", "/etc"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Copying a file into a folder of 1 000 entries sends exactly the requests copying it into an empty folder does:
    /// nothing at the target is learned without listing the folder (docs/adr/0023 §6). Counted on the server, which is
    /// deterministic where time is not.
    /// </summary>
    /// <summary>
    /// Several files at once into a disk that fills (docs/adr/0024 §5): what does not fit fails as a failure, not a lost
    /// connection, so the operation is not interrupted. A small file written after the big one filled the disk fails
    /// too, rightly; one written before lands. Which ones that is depends on timing: the session test pins it.
    /// </summary>
    [Fact]
    public async Task AFullDiskFailsOnlyTheFileThatDoesNotFit()
    {
        await File.WriteAllBytesAsync(_local.Combine("big.bin"), new byte[4 << 20], TestContext.Current.CancellationToken);
        string[] smalls = new string[6];
        for (int i = 0; i < smalls.Length; i++)
        {
            smalls[i] = "small" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Write(smalls[i], new string('x', 16 * 1024));
        }

        string folder = SshTestServer.SmallFileSystem + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("mkdir", folder);
        VfsPath target = new("sftp", folder) { Authority = server.Authority };

        OperationReport copy = await Run.RunAsync(new CopyRequest([Local("big.bin"), .. smalls.Select(Local)], target));

        Assert.Equal(OperationEnd.Completed, copy.End);
        Assert.Contains(copy.Failed, f => f.Path == Local("big.bin"));
        Assert.All(copy.Failed, f => Assert.IsType<Tekium.Commander.Abstractions.Listing.Failed>(f.Error.Value));
        string[] landed = server.Server.Exec("ls", "-A", folder).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(smalls.Length + 1, landed.Length + copy.Failed.Count);
        Assert.DoesNotContain("big.bin", landed);
        Assert.DoesNotContain(landed, n => n.StartsWith(".tekium-", StringComparison.Ordinal));
        server.Server.Exec("rm", "-rf", folder);   // the small disk is shared by the tests on this server
    }

    /// <summary>
    /// A copy within one server into a disk that fills: the file being read holds the same connection the refused
    /// write retires. Retiring must not wait for that reader, which closes only after the writer does.
    /// </summary>
    [Fact]
    public async Task AFullDiskOnACopyWithinTheServerEndsPromptly()
    {
        server.Server.Exec("sh", "-c", $"head -c 4194304 /dev/zero > {_remote}/big.bin");
        string folder = SshTestServer.SmallFileSystem + "/" + Guid.NewGuid().ToString("N");
        server.Server.Exec("mkdir", folder);
        VfsPath target = new("sftp", folder) { Authority = server.Authority };
        try
        {
            OperationReport copy = await Run.RunAsync(new CopyRequest([Remote("big.bin")], target)).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(OperationEnd.Completed, copy.End);
            Assert.IsType<Tekium.Commander.Abstractions.Listing.Failed>(Assert.Single(copy.Failed).Error.Value);
            Assert.Equal("", server.Server.Exec("ls", "-A", folder));
        }
        finally
        {
            server.Server.Exec("rm", "-rf", folder);
        }
    }

    /// <summary>Downloads go several at once too: every file arrives whole.</summary>
    [Fact]
    public async Task ManyFilesDownloadAtOnceWhole()
    {
        server.Server.Exec("sh", "-c", $"mkdir {_remote}/many && cd {_remote}/many && for i in $(seq 40); do head -c $((i * 3000)) /dev/urandom > f$i; done");
        Directory.CreateDirectory(_local.Combine("back"));

        OperationReport download = await Run.RunAsync(new CopyRequest([Remote("many")], Local("back")));

        Assert.Equal(OperationEnd.Completed, download.End);
        Assert.Empty(download.Failed);
        string sums = server.Server.Exec("sh", "-c", $"cd {_remote}/many && for i in $(seq 40); do md5sum f$i; done");
        foreach (string line in sums.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split("  ");
            byte[] local = await File.ReadAllBytesAsync(_local.Combine("back/many/" + parts[1]), TestContext.Current.CancellationToken);
#pragma warning disable CA5351 // A checksum to compare content, not security.
            Assert.Equal(parts[0], Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(local)));
#pragma warning restore CA5351
        }
    }

    /// <summary>
    /// A server that goes away with several files in flight: one lost connection in the report, the operation
    /// interrupted, within the bound, and nothing truncated under a real name.
    /// </summary>
    [Fact]
    public async Task ALostServerWithManyFilesInFlightIsReportedOnce()
    {
        using var doomed = await SftpServerFixture.StartAnotherAsync();
        await using var sessions = new SftpSessions(SftpServerFixture.For(doomed), TimeSpan.FromSeconds(5));
        var engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), new SftpFileSystem(sessions));
        for (int i = 0; i < 30; i++)
        {
            await File.WriteAllBytesAsync(_local.Combine("f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)), new byte[2 << 20], TestContext.Current.CancellationToken);
        }

        VfsPath target = new("sftp", SshTestServer.Home) { Authority = SftpServerFixture.AuthorityOf(doomed) };
        engine.Observer.OnProgress = p =>
        {
            if (p.BytesDone > 0)
            {
                engine.Observer.OnProgress = null;
                doomed.Kill();
            }
        };
        var clock = System.Diagnostics.Stopwatch.StartNew();

        OperationReport copy = await engine.RunAsync(new CopyRequest([Local("")], target)).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        TestContext.Current.SendDiagnosticMessage($"lost server with files in flight: ended after {clock.Elapsed.TotalSeconds:F1} s");
        Assert.Equal(OperationEnd.Interrupted, copy.End);
        Assert.IsType<Tekium.Commander.Abstractions.Files.Unavailable>(Assert.Single(copy.Failed).Error.Value);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task CopyingIntoAFullFolderSendsNoMoreRequestsThanIntoAnEmptyOne()
    {
        using SshTestServer traced = await SftpServerFixture.StartTracedAsync();
        traced.Exec("sh", "-c", $"cd {SshTestServer.Home} && mkdir empty full && cd full && seq 1000 | sed 's/^/f/' | xargs touch");
        await using var sessions = new SftpSessions(SftpServerFixture.For(traced));
        var provider = new SftpFileSystem(sessions);
        var engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), provider);
        VfsPath At(string path) => new("sftp", SshTestServer.Home + path) { Authority = SftpServerFixture.AuthorityOf(traced) };
        Write("a.txt", "a");
        await provider.StatAsync(At(""), TestContext.Current.CancellationToken);   // connected first

        List<string> intoEmpty = await RequestsAsync(traced, () => engine.RunAsync(new CopyRequest([Local("a.txt")], At("/empty"))));
        List<string> intoFull = await RequestsAsync(traced, () => engine.RunAsync(new CopyRequest([Local("a.txt")], At("/full"))));

        Assert.DoesNotContain(intoFull, r => r.Contains("opendir", StringComparison.Ordinal));
        Assert.Equal(intoEmpty.Count, intoFull.Count);
        Assert.Equal("a", traced.Exec("cat", SshTestServer.Home + "/full/a.txt"));
        TestContext.Current.SendDiagnosticMessage($"one small file copied: {intoFull.Count} requests");
    }

    /// <summary>
    /// What each more file costs in requests, all in series: copying 3 files against 1, halved (docs/adr/0023 §8). The
    /// count is pinned, so a call that adds round trips per file shows here; lower it when one is removed.
    /// </summary>
    [Fact]
    public async Task EachFileCostsAKnownNumberOfRequests()
    {
        using SshTestServer traced = await SftpServerFixture.StartTracedAsync();
        await using var sessions = new SftpSessions(SftpServerFixture.For(traced));
        var provider = new SftpFileSystem(sessions);
        var engine = new Engine(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), provider);
        VfsPath home = new("sftp", SshTestServer.Home) { Authority = SftpServerFixture.AuthorityOf(traced) };
        Write("one/a.txt", "a");
        Write("three/a.txt", "a");
        Write("three/b.txt", "b");
        Write("three/c.txt", "c");
        await provider.StatAsync(home, TestContext.Current.CancellationToken);   // connected first

        List<string> one = await RequestsAsync(traced, () => engine.RunAsync(new CopyRequest([Local("one")], home)), done: 1);
        List<string> three = await RequestsAsync(traced, () => engine.RunAsync(new CopyRequest([Local("three")], home)), done: 3);

        int perFile = (three.Count - one.Count) / 2;
        TestContext.Current.SendDiagnosticMessage($"one file: {one.Count} requests, three: {three.Count}, each more file: {perFile}");
        TestContext.Current.SendDiagnosticMessage(string.Join(" | ", one));
        Assert.Equal(19, perFile);
    }

    private static async Task<List<string>> RequestsAsync(SshTestServer traced, Func<Task<OperationReport>> operation, int done = 1)
    {
        int before = traced.SftpRequests().Count;
        OperationReport report = await operation();
        Assert.Equal(done, report.Done);
        return [.. traced.SftpRequests().Skip(before)];
    }

    /// <summary>docs/adr/0062: two files on one server, read at once, and one there against one here.</summary>
    [Fact]
    public async Task FilesAreComparedByContentOnTheServerAndAgainstALocalOne()
    {
        byte[] content = new byte[(2 * Comparing.ContentComparer.ChunkSize) + 999];
        for (int i = 0; i < content.Length; i++)
        {
            content[i] = (byte)((i % 253) ^ (i >> 10));
        }

        Directory.CreateDirectory(_local.Combine("src"));
        await File.WriteAllBytesAsync(_local.Combine("src/a.bin"), content, TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(_local.Combine("src/b.bin"), content, TestContext.Current.CancellationToken);
        content[^1] ^= 1;
        await File.WriteAllBytesAsync(_local.Combine("src/c.bin"), content, TestContext.Current.CancellationToken);
        Assert.Empty((await Run.RunAsync(new CopyRequest([Local("src")], Remote("")))).Failed);

        OperationReport same = await Run.RunAsync(new CompareRequest(Remote("src/a.bin"), Remote("src/b.bin")));
        OperationReport changed = await Run.RunAsync(new CompareRequest(Remote("src/a.bin"), Local("src/c.bin")));

        Assert.Equal(new Comparing.SameContent(content.Length), Assert.IsType<Comparing.SameContent>(Assert.NotNull(same.Comparison).Value));
        Assert.Equal(new Comparing.DifferentContent(content.Length - 1), Assert.IsType<Comparing.DifferentContent>(Assert.NotNull(changed.Comparison).Value));
    }

    private void Write(string relative, string content)
    {
        string path = _local.Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Encoding.UTF8);
        File.SetLastWriteTimeUtc(path, Old);
    }

    private VfsPath Local(string relative) => VfsPath.Local(_local.Combine(relative));

    private VfsPath Remote(string relative) =>
        new("sftp", relative.Length == 0 ? _remote : _remote + "/" + relative) { Authority = server.Authority };

    private string[] RemoteTree() =>
        [.. server.Server.Exec("sh", "-c", $"cd {_remote} && find . -mindepth 1 | sed 's|^./||' | LC_ALL=C sort")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)];
}
