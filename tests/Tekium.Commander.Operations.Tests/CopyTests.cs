using Tekium.Commander.Abstractions;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

public sealed class CopyTests
{
    private readonly MemoryFileSystem _fs = new();
    private readonly Engine _engine;

    public CopyTests()
    {
        _engine = new Engine(_fs);
        _fs.AddDirectory("/src");
        _fs.AddDirectory("/dst");
    }

    [Fact]
    public async Task FolderTreeArrivesWithContentTimesAndModes()
    {
        _fs.AddDirectory("/src/docs");
        _fs.AddDirectory("/src/docs/empty");
        _fs.AddFile("/src/docs/a.txt", "alpha", lastWriteUtcTicks: 111, mode: 0b111_101_101);
        _fs.AddFile("/src/docs/b.txt", "beta", lastWriteUtcTicks: 222);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/docs");

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.Empty(report.Failed);
        Assert.Empty(report.Skipped);
        Assert.Equal(
            ["/dst/docs/", "/dst/docs/a.txt", "/dst/docs/b.txt", "/dst/docs/empty/", "/src/docs/", "/src/docs/a.txt", "/src/docs/b.txt", "/src/docs/empty/"],
            _fs.Tree().Where(p => p != "/dst/" && p != "/src/"));
        Assert.Equal("alpha", _fs.Content("/dst/docs/a.txt"));
        Assert.Equal(111, _fs.Snapshot("/dst/docs/a.txt").LastWriteUtcTicks);
        Assert.Equal(0b111_101_101, _fs.Snapshot("/dst/docs/a.txt").UnixMode);
    }

    [Fact]
    public async Task EveryFileIsWrittenUnderATemporaryNameAndRenamedIntoPlace()
    {
        _fs.AddFile("/src/a.txt", "alpha");

        await _engine.CopyAsync(_fs, "/dst", "/src/a.txt");

        string create = Assert.Single(_fs.Calls, c => c.StartsWith("create ", StringComparison.Ordinal));
        string temporary = create["create ".Length..];
        Assert.StartsWith("/dst/.tekium-", temporary, StringComparison.Ordinal);
        Assert.Contains($"rename {temporary} /dst/a.txt NoReplace", _fs.Calls);
    }

    [Fact]
    public async Task AFailureMidFileLeavesNothingBehindAndTheBatchGoesOn()
    {
        _fs.AddFile("/src/a.txt", "will fail");
        _fs.AddFile("/src/b.txt", "fine");
        _fs.FailOn(MemoryOp.Read, "/src/a.txt", MemoryFault.Failed);

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt", "/src/b.txt");

        Assert.Equal("/src/a.txt", Assert.Single(report.Failed).Path.Path);
        Assert.Equal(["/dst/", "/dst/b.txt"], DstTree());
        Assert.Equal(OperationEnd.Completed, report.End);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public async Task EachSourceIsReportedDoneOnceAndAFailedOneNever(int width)
    {
        _fs.AddFile("/src/a.txt", "alpha");
        _fs.AddFile("/src/bad.txt", "will fail");
        _fs.AddDirectory("/src/docs");
        _fs.AddFile("/src/docs/c.txt", "gamma");
        _fs.AddDirectory("/src/half");
        _fs.AddFile("/src/half/ok.txt", "fine");
        _fs.AddFile("/src/half/no.txt", "will fail");
        _fs.FailOn(MemoryOp.Read, "/src/bad.txt", MemoryFault.Failed);
        _fs.FailOn(MemoryOp.Read, "/src/half/no.txt", MemoryFault.Failed);
        _engine.Width = width;

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/a.txt", "/src/bad.txt", "/src/docs", "/src/half");

        Assert.Equal(2, report.Failed.Count);
        // A folder only once everything under it is done: one file failing inside keeps it from being reported.
        Assert.Equal(["/src/a.txt", "/src/docs"], _engine.Observer.SourcesDone.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ASourceIsReportedDoneBeforeTheNextOneStarts()
    {
        _fs.AddFile("/src/a.txt", "alpha");
        _fs.AddFile("/src/b.txt", "beta");
        _engine.Width = 1;
        int doneWhenBStarted = -1;
        _engine.Time = new SteppingTime();
        _engine.Observer.OnProgress = p =>
        {
            if (p.Current.Path == "/src/b.txt" && doneWhenBStarted < 0)
            {
                doneWhenBStarted = _engine.Observer.SourcesDone.Count;
            }
        };

        await _engine.CopyAsync(_fs, "/dst", "/src/a.txt", "/src/b.txt");

        Assert.Equal(1, doneWhenBStarted);
        Assert.Equal(["/src/a.txt", "/src/b.txt"], _engine.Observer.SourcesDone);
    }

    [Fact]
    public async Task OneFileAtATimeReportsItsOwnBytesAndTheNextStartsFromZero()
    {
        int size = 3 * Abstractions.Files.StreamedCopy.BufferSize;
        _fs.AddFile("/src/a.bin", new string('a', size));
        _fs.AddFile("/src/b.bin", new string('b', size / 3));
        _engine.Width = 1;
        _engine.Time = new SteppingTime();

        await _engine.CopyAsync(_fs, "/dst", "/src/a.bin", "/src/b.bin");

        List<OperationProgress> a = [.. _engine.Observer.Reports.Where(p => p.Current.Path == "/src/a.bin")];
        List<OperationProgress> b = [.. _engine.Observer.Reports.Where(p => p.Current.Path == "/src/b.bin")];
        Assert.All(a, p => Assert.Equal(size, p.CurrentTotal));
        Assert.Equal(0, a[0].CurrentDone);
        Assert.Contains(a, p => p.CurrentDone > 0 && p.CurrentDone < size);   // in between: the bar moves
        Assert.Equal(size, a[^1].CurrentDone);
        Assert.Equal(0, b[0].CurrentDone);
        Assert.Equal(size / 3, b[0].CurrentTotal);
        Assert.Equal(size / 3, b[^1].CurrentDone);
        Assert.True(_engine.Observer.Reports[^1].Elapsed > TimeSpan.Zero);
    }

    [Fact]
    public async Task SeveralFilesAtOnceReportNoFileOfTheirOwn()
    {
        _fs.AddFile("/src/a.bin", new string('a', 3 * Abstractions.Files.StreamedCopy.BufferSize));
        _fs.AddFile("/src/b.bin", new string('b', 3 * Abstractions.Files.StreamedCopy.BufferSize));
        _engine.Width = 8;
        _engine.Time = new SteppingTime();

        await _engine.CopyAsync(_fs, "/dst", "/src/a.bin", "/src/b.bin");

        Assert.Contains(_engine.Observer.Reports, p => p.BytesDone > 0);
        Assert.All(_engine.Observer.Reports, p => Assert.Equal(0, p.CurrentTotal));
    }

    [Fact]
    public async Task FullDiskFailsTheFilesThatDoNotFitAndKeepsTheOnesThatDo()
    {
        var small = new MemoryFileSystem(capacity: 50);   // sources take 35: a copy of a (10) fits, of b (25) does not
        var engine = new Engine(small);
        small.AddDirectory("/src");
        small.AddDirectory("/dst");
        small.AddFile("/src/a.txt", new string('a', 10));
        small.AddFile("/src/b.txt", new string('b', 25));

        OperationReport report = await engine.CopyAsync(small, "/dst", "/src/a.txt", "/src/b.txt");

        Assert.Equal("/src/b.txt", Assert.Single(report.Failed).Path.Path);
        Assert.IsType<Abstractions.Files.NoSpace>(report.Failed[0].Error.Value);
        Assert.Equal(["/dst/", "/dst/a.txt", "/src/", "/src/a.txt", "/src/b.txt"], small.Tree());
    }

    [Fact]
    public async Task CancelMidFileRemovesThePartialFileAndKeepsWhatWasDone()
    {
        _fs.AddFile("/src/a.txt", "first");
        _fs.AddFile("/src/b.txt", new string('x', 3 * Abstractions.Files.StreamedCopy.BufferSize));
        using var cancel = new CancellationTokenSource();
        _engine.Time = new SteppingTime();
        _engine.Observer.OnProgress = p =>
        {
            if (p.Current.Path == "/src/b.txt" && p.BytesDone > 5)
            {
                cancel.Cancel();
            }
        };

        OperationReport report = await _engine.CancellableAsync(new CopyRequest(Engine.Paths(_fs, ["/src/a.txt", "/src/b.txt"]), _fs.Path("/dst")), cancel.Token);

        Assert.Equal(OperationEnd.Cancelled, report.End);
        Assert.Equal(["/dst/", "/dst/a.txt"], DstTree());
        Assert.Single(report.Journal.Steps);
    }

    [Fact]
    public async Task CancelledWhileResolvingTheSourcesEndsCancelled()
    {
        _fs.AddFile("/src/a.txt", "a");
        using var cancel = new CancellationTokenSource();
        _fs.BeforeCall = call =>
        {
            if (call.StartsWith("stat /src/a.txt", StringComparison.Ordinal))
            {
                cancel.Cancel();
            }
        };

        OperationReport report = await _engine.CancellableAsync(new CopyRequest([_fs.Path("/src/a.txt")], _fs.Path("/dst")), cancel.Token);

        Assert.Equal(OperationEnd.Cancelled, report.End);
        Assert.False(_fs.Exists("/dst/a.txt"));
    }

    [Fact]
    public async Task AFolderIsNeverCopiedIntoItself()
    {
        _fs.AddDirectory("/src/d");
        _fs.AddFile("/src/d/a.txt", "a");

        OperationReport report = await _engine.CopyAsync(_fs, "/src/d", "/src/d");

        Assert.Equal(SkipReason.IntoItself, Assert.Single(report.Skipped).Reason);
        Assert.Equal(["/src/", "/src/d/", "/src/d/a.txt"], _fs.Tree().Where(p => !p.StartsWith("/dst", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AFolderIsNeverCopiedIntoItselfThroughALink()
    {
        _fs.AddDirectory("/src/d");
        _fs.AddDirectory("/src/d/inner");
        _fs.AddFile("/src/d/a.txt", "a");
        _fs.AddLink("/src/alias", toDirectory: true, target: "/src/d/inner");

        OperationReport report = await _engine.CopyAsync(_fs, "/src/alias", "/src/d");

        Assert.Equal(SkipReason.IntoItself, Assert.Single(report.Skipped).Reason);
        Assert.Equal(["/src/", "/src/alias", "/src/d/", "/src/d/a.txt", "/src/d/inner/"], _fs.Tree().Where(p => !p.StartsWith("/dst", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AFileCopiedOntoItselfIsRefusedWithoutAsking()
    {
        _fs.AddFile("/src/a.txt", "precious");

        // No scripted answer: asking would throw.
        OperationReport report = await _engine.CopyAsync(_fs, "/src", "/src/a.txt");

        Assert.Equal(SkipReason.SameEntry, Assert.Single(report.Skipped).Reason);
        Assert.Equal("precious", _fs.Content("/src/a.txt"));
    }

    [Fact]
    public async Task LinksAreReportedNotFollowed()
    {
        _fs.AddDirectory("/src/d");
        _fs.AddLink("/src/d/link", toDirectory: true);
        _fs.AddFile("/src/d/a.txt", "a");

        OperationReport report = await _engine.CopyAsync(_fs, "/dst", "/src/d");

        ItemSkipped skipped = Assert.Single(report.Skipped);
        Assert.Equal(("/src/d/link", SkipReason.Link), (skipped.Path.Path, skipped.Reason));
        Assert.Equal(["/dst/", "/dst/d/", "/dst/d/a.txt"], DstTree());
    }

    [Fact]
    public async Task ATargetThatCannotWriteFailsEverySource()
    {
        var readOnly = new ReadOnlyProvider();
        var engine = new Engine(_fs, readOnly);
        _fs.AddFile("/src/a.txt", "a");

        OperationReport report = await engine.RunAsync(new CopyRequest([_fs.Path("/src/a.txt")], new VfsPath(readOnly.Scheme, "/")));

        Assert.IsType<NotWritable>(Assert.Single(report.Failed).Error.Value);
    }

    [Fact]
    public async Task CopyBetweenProvidersStreams()
    {
        var other = new MemoryFileSystem("mem2");
        var engine = new Engine(_fs, other);
        other.AddDirectory("/in");
        _fs.AddFile("/src/a.txt", "across", lastWriteUtcTicks: 77);

        OperationReport report = await engine.RunAsync(new CopyRequest([_fs.Path("/src/a.txt")], other.Path("/in")));

        Assert.Equal(1, report.Done);
        Assert.Equal("across", other.Content("/in/a.txt"));
        Assert.Equal(77, other.Snapshot("/in/a.txt").LastWriteUtcTicks);
    }

    [Fact]
    public async Task ProgressEndsAtTheTotals()
    {
        _fs.AddFile("/src/a.txt", "12345");
        _fs.AddFile("/src/b.txt", "678");

        await _engine.CopyAsync(_fs, "/dst", "/src/a.txt", "/src/b.txt");

        OperationProgress last = _engine.Observer.Reports[^1];
        Assert.Equal((2, 2, 8L, 8L, false), (last.FilesDone, last.FilesTotal, last.BytesDone, last.BytesTotal, last.Scanning));
    }

    private string[] DstTree() => [.. _fs.Tree().Where(p => p.StartsWith("/dst", StringComparison.Ordinal))];
}
