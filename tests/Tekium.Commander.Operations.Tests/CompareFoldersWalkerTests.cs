using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Operations.Comparing;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>Compare folders by content in the queue (docs/adr/0063 §6): one answer per pair, in order.</summary>
public sealed class CompareFoldersWalkerTests
{
    private readonly MemoryFileSystem _left = new("left");
    private readonly MemoryFileSystem _right = new("right");
    private readonly Engine _engine;

    public CompareFoldersWalkerTests()
    {
        _engine = new Engine(_left, _right) { Time = new SteppingTime() };
        _left.AddDirectory("/l");
        _right.AddDirectory("/r");
    }

    [Fact]
    public async Task EachPairGetsItsAnswerInOrder()
    {
        Add("same.txt", "hello", "hello");
        Add("differs.txt", "hello", "hellO");
        Add("empty.txt", "", "");

        OperationReport report = await RunAsync("same.txt", "differs.txt", "empty.txt");

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.NotNull(report.Comparisons);
        Assert.Equal(new SameContent(5), report.Comparisons[0].Value);
        Assert.Equal(new DifferentContent(4), report.Comparisons[1].Value);
        Assert.Equal(new SameContent(0), report.Comparisons[2].Value);
        Assert.Equal(3, report.Done);
        Assert.Empty(report.Failed);
        Assert.True(report.Journal.IsEmpty);
    }

    [Fact]
    public async Task APairThatCannotBeReadIsReportedAndTheNextIsStillCompared()
    {
        Add("locked.txt", "hello", "hello");
        Add("after.txt", "hello", "hello");
        _right.FailOn(MemoryOp.OpenRead, "/r/locked.txt", MemoryFault.Denied);

        OperationReport report = await RunAsync("locked.txt", "after.txt");

        Assert.Equal(OperationEnd.Completed, report.End);
        Assert.IsType<ComparisonFailed>(report.Comparisons![0].Value);
        Assert.Equal(new SameContent(5), report.Comparisons[1].Value);
        ItemFailed failed = Assert.Single(report.Failed);
        Assert.Equal(_right.Path("/r/locked.txt"), failed.Path);
        Assert.IsType<Denied>(failed.Error.Value);
    }

    [Fact]
    public async Task AConnectionLostStopsAtThatPair()
    {
        // The other pairs would each wait on a dead server: the outage ends the comparison, reported once.
        Add("a.txt", "hello", "hello");
        Add("b.txt", "hello", "hello");
        Add("c.txt", "hello", "hello");
        _right.FailOn(MemoryOp.OpenRead, "/r/a.txt", MemoryFault.Unavailable);

        OperationReport report = await RunAsync("a.txt", "b.txt", "c.txt");

        Assert.NotEqual(OperationEnd.Completed, report.End);
        Assert.Null(report.Comparisons);
        Assert.IsType<Unavailable>(Assert.Single(report.Failed).Error.Value);
        Assert.DoesNotContain(_right.Calls, c => c.Contains("/r/b.txt", StringComparison.Ordinal) && c.StartsWith("open", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFileThatChangedSizeSinceTheListingSaysSo()
    {
        Add("grew.txt", "hello", "hello, world");

        OperationReport report = await RunAsync("grew.txt");

        Assert.Equal(new DifferentSize(5, 12), report.Comparisons![0].Value);
    }

    [Fact]
    public async Task ProgressCountsToTheBytesOfThePairs()
    {
        Add("a.txt", "hello", "hello");
        Add("b.txt", "0123456789", "0123456789");
        var request = new CompareFoldersRequest([Pair("a.txt"), Pair("b.txt")], 15);

        await _engine.RunAsync(request);

        OperationProgress last = _engine.Observer.Reports[^1];
        Assert.Equal(2, last.FilesTotal);
        Assert.Equal(15, last.BytesTotal);
        Assert.Equal(15, last.BytesDone);
        Assert.Equal(2, last.FilesDone);
    }

    [Fact]
    public async Task CancelledThereAreNoAnswers()
    {
        Add("a.txt", "hello", "hello");
        Add("b.txt", "hello", "hello");
        using var stop = new CancellationTokenSource();
        _engine.Observer.OnProgress = p =>
        {
            if (p.FilesDone == 1)
            {
                stop.Cancel();
            }
        };

        OperationReport report = await _engine.CancellableAsync(new CompareFoldersRequest([Pair("a.txt"), Pair("b.txt")], 10), stop.Token);

        Assert.Equal(OperationEnd.Cancelled, report.End);
        Assert.Null(report.Comparisons);
    }

    private Task<OperationReport> RunAsync(params string[] names) =>
        _engine.RunAsync(new CompareFoldersRequest([.. names.Select(Pair)], 0));

    private ComparePair Pair(string name) => new(_left.Path("/l/" + name), _right.Path("/r/" + name));

    private void Add(string name, string left, string right)
    {
        _left.AddFile("/l/" + name, left);
        _right.AddFile("/r/" + name, right);
    }
}
