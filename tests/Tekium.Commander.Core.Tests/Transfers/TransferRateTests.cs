using Tekium.Commander.Core.Transfers;
using Xunit;

namespace Tekium.Commander.Core.Tests.Transfers;

public sealed class TransferRateTests
{
    private const long MB = 1_000_000;
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    [Fact]
    public void NothingIsEstimatedBeforeTheWarmUp()
    {
        var rate = new TransferRate();
        TimeSpan at = TimeSpan.Zero;
        long done = 0;
        while (at < TransferRate.WarmUp - Tick)
        {
            rate.Sample(at, done);
            at += Tick;
            done += 5 * MB;
        }

        Assert.Null(rate.BytesPerSecond);
        Assert.Null(rate.Remaining(done, 10_000 * MB));
    }

    [Fact]
    public void ASteadyRateIsMeasuredAndGivesTheTimeLeft()
    {
        var rate = new TransferRate();
        (TimeSpan at, long done) = Feed(rate, TimeSpan.Zero, 0, 50 * MB, TimeSpan.FromSeconds(10));

        Assert.Equal(50 * MB, rate.BytesPerSecond!.Value, 50 * MB * 0.01);
        TimeSpan left = rate.Remaining(done, done + 500 * MB)!.Value;
        Assert.Equal(10, left.TotalSeconds, 0.2);
        Assert.True(at > TransferRate.WarmUp);
    }

    [Fact]
    public void AFastStartFollowedByASlowSteadyRateConvergesToTheSlowOne()
    {
        // A USB stick: the OS takes the first bytes into its write cache at memory speed, then the disk sets the pace.
        var rate = new TransferRate();
        (TimeSpan at, long done) = Feed(rate, TimeSpan.Zero, 0, 1_000 * MB, TimeSpan.FromSeconds(3));
        Feed(rate, at, done, 30 * MB, TimeSpan.FromSeconds(30));

        Assert.Equal(30 * MB, rate.BytesPerSecond!.Value, 30 * MB * 0.1);
    }

    [Fact]
    public void AStallCountsAndIsForgottenOnceBytesFlowAgain()
    {
        // A disk that stops taking writes for a while: the engine reports nothing until the next buffer goes, and the
        // time is real time the copy took. (Time spent on a question to the user is not: the engine leaves it out.)
        var rate = new TransferRate();
        (TimeSpan at, long done) = Feed(rate, TimeSpan.Zero, 0, 40 * MB, TimeSpan.FromSeconds(10));
        at += TimeSpan.FromSeconds(10);
        done += 4 * MB;
        rate.Sample(at, done);
        Assert.True(rate.BytesPerSecond < 10 * MB);

        Feed(rate, at, done, 40 * MB, TimeSpan.FromSeconds(20));
        Assert.Equal(40 * MB, rate.BytesPerSecond!.Value, 40 * MB * 0.05);
    }

    [Fact]
    public void ReportsSecondsApartStillGiveTheRate()
    {
        // A slow link: one buffer every second or more.
        var rate = new TransferRate();
        TimeSpan at = TimeSpan.Zero;
        long done = 0;
        for (int i = 0; i < 20; i++)
        {
            rate.Sample(at, done);
            at += TimeSpan.FromSeconds(1);
            done += 100_000;
        }

        Assert.Equal(100_000, rate.BytesPerSecond!.Value, 100_000 * 0.05);
    }

    [Fact]
    public void NothingIsLeftOnceEverythingIsDone()
    {
        var rate = new TransferRate();
        (_, long done) = Feed(rate, TimeSpan.Zero, 0, 50 * MB, TimeSpan.FromSeconds(10));

        Assert.Equal(TimeSpan.Zero, rate.Remaining(done, done));
        Assert.Equal(TimeSpan.Zero, rate.Remaining(done, done - 1));   // the walk counted less than went: never negative
    }

    [Fact]
    public void ATotalThatGrowsGivesALongerTimeLeft()
    {
        var rate = new TransferRate();
        (_, long done) = Feed(rate, TimeSpan.Zero, 0, 50 * MB, TimeSpan.FromSeconds(10));

        Assert.True(rate.Remaining(done, done + 1_000 * MB) > rate.Remaining(done, done + 100 * MB));
    }

    [Fact]
    public void SamplesWithoutTimePassingChangeNothing()
    {
        var rate = new TransferRate();
        (TimeSpan at, long done) = Feed(rate, TimeSpan.Zero, 0, 50 * MB, TimeSpan.FromSeconds(10));
        double before = rate.BytesPerSecond!.Value;

        rate.Sample(at, done + 500 * MB);   // same instant: no rate can be drawn from it

        Assert.Equal(before, rate.BytesPerSecond!.Value);
    }

    /// <summary>Feeds samples every 100 ms at <paramref name="perSecond"/> for <paramref name="span"/>.</summary>
    private static (TimeSpan At, long Done) Feed(TransferRate rate, TimeSpan at, long done, long perSecond, TimeSpan span)
    {
        TimeSpan end = at + span;
        while (at < end)
        {
            at += Tick;
            done += (long)(perSecond * Tick.TotalSeconds);
            rate.Sample(at, done);
        }

        return (at, done);
    }
}
