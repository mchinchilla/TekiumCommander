using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Operations;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>What the progress strip says and shows, from the engine's reports (docs/adr/0014).</summary>
public sealed class ProgressTextTests : IDisposable
{
    private const long MB = 1_000_000;
    private static readonly VfsPath Current = new("file", "/src/big.zip");

    private readonly RowFormat _format = Formats.Invariant();
    private readonly OperationQueue _queue;
    private readonly OperationsViewModel _operations;
    private readonly UiObserver _observer;

    public ProgressTextTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new MemoryModule(new MemoryFileSystem()));
        _queue = new OperationQueue(catalog, TimeProvider.System);
        _operations = new OperationsViewModel(_queue, catalog, _format);
        _observer = new UiObserver(_operations, "Copying");
    }

    public void Dispose() => _queue.Dispose();

    [Fact]
    public void BeforeTheRateIsKnownOnlyEntriesAndBytesAreShown()
    {
        _operations.Show(_observer, Report(done: 10 * MB, total: 200 * MB, at: TimeSpan.FromSeconds(1)));

        Assert.Equal($"1 of 3 files · {_format.Size(10 * MB)} of {_format.Size(200 * MB)}", _operations.ProgressText);
    }

    [Theory]
    [InlineData(120, "15 seconds left")]          // 12 s, rounded up to 5
    [InlineData(6_050, "11 minutes left")]        // 605 s
    [InlineData(40_000, "1 hour 7 min left")]     // 4000 s
    [InlineData(80_000, "2 hours 14 min left")]   // 8000 s
    public void OnceTheRateIsKnownItAndTheTimeLeftAreShown(long leftMB, string expected)
    {
        long done = Steady(10 * MB, TimeSpan.FromSeconds(10), done => done + leftMB * MB);

        Assert.Equal(
            $"1 of 3 files · {_format.Size(done)} of {_format.Size(done + leftMB * MB)} · {_format.Size(10 * MB)}/s · {expected}",
            _operations.ProgressText);
    }

    [Fact]
    public void OneSecondLeftIsStillFive()
    {
        long done = Steady(10 * MB, TimeSpan.FromSeconds(10), done => done + 5 * MB);

        Assert.EndsWith(" · 5 seconds left", _operations.ProgressText, StringComparison.Ordinal);
    }

    [Fact]
    public void SpeedAndTimeLeftChangeOnceASecondNotWithEveryReport()
    {
        long done = Steady(10 * MB, TimeSpan.FromSeconds(10), done => done + 120 * MB);
        string shown = _operations.ProgressText;

        // Twice as fast for half a second: the bytes move at once, speed and time left wait for the next second.
        _operations.Show(_observer, Report(done + 10 * MB, done + 120 * MB, TimeSpan.FromSeconds(10.5)));

        Assert.EndsWith(shown[shown.IndexOf("/s", StringComparison.Ordinal)..], _operations.ProgressText, StringComparison.Ordinal);
        Assert.Contains(_format.Size(done + 10 * MB), _operations.ProgressText, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutBytesOnlyEntriesAreShown()
    {
        // A delete counts entries, not bytes.
        _operations.Show(_observer, new OperationProgress(1, 3, 0, 0, Current, Scanning: false, Elapsed: TimeSpan.FromSeconds(10)));

        Assert.Equal("1 of 3 files", _operations.ProgressText);
        Assert.False(_operations.ShowsFileBar);
    }

    [Fact]
    public void ALargeFileOfSeveralGetsItsOwnBar()
    {
        _operations.Show(_observer, Report(done: 300 * MB, total: 1_000 * MB, at: TimeSpan.FromSeconds(1), currentDone: 25 * MB, currentTotal: 100 * MB));

        Assert.True(_operations.ShowsFileBar);
        Assert.Equal(0.25, _operations.FileFraction, 3);
    }

    [Theory]
    [InlineData(1, 1_000)]       // small: it would only flash
    [InlineData(1_000, 1_000)]   // the whole operation: the main bar already is it
    [InlineData(0, 1_000)]       // several files at once, or a folder: no one file to follow
    public void NoFileBarWhenItWouldSayNothing(long currentTotalMB, long totalMB)
    {
        _operations.Show(_observer, Report(done: 0, total: totalMB * MB, at: TimeSpan.FromSeconds(1), currentTotal: currentTotalMB * MB));

        Assert.False(_operations.ShowsFileBar);
    }

    [Fact]
    public void WhileCountingNothingButThatIsShown()
    {
        _operations.Show(_observer, Report(done: 0, total: 1_000 * MB, at: TimeSpan.FromSeconds(1), currentTotal: 100 * MB) with { Scanning = true });

        Assert.Equal("Counting…", _operations.ProgressText);
        Assert.False(_operations.ShowsFileBar);
    }

    /// <summary>Reports every 100 ms at <paramref name="perSecond"/> for <paramref name="span"/>; the total is asked per report.</summary>
    private long Steady(long perSecond, TimeSpan span, Func<long, long> total)
    {
        long done = 0;
        for (TimeSpan at = TimeSpan.Zero; at <= span; at += TimeSpan.FromMilliseconds(100))
        {
            done = (long)(perSecond * at.TotalSeconds);
            _operations.Show(_observer, Report(done, total(done), at));
        }

        return done;
    }

    private static OperationProgress Report(long done, long total, TimeSpan at, long currentDone = 0, long currentTotal = 0) =>
        new(1, 3, done, total, Current, Scanning: false, currentDone, currentTotal, at);
}
