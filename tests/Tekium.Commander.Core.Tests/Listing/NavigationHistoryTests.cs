using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Listing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Listing;

public sealed class NavigationHistoryTests
{
    private static readonly VfsPath A = VfsPath.Local("/a");
    private static readonly VfsPath B = VfsPath.Local("/b");
    private static readonly VfsPath C = VfsPath.Local("/c");

    [Fact]
    public void BackAndForwardWalkTheVisitedPaths()
    {
        var history = new NavigationHistory();
        history.Visit(A);
        history.Visit(B);
        history.Visit(C);

        Assert.True(history.TryBack(out VfsPath back));
        Assert.Equal(B, back);
        Assert.True(history.TryBack(out back));
        Assert.Equal(A, back);
        Assert.False(history.TryBack(out _));
        Assert.True(history.TryForward(out VfsPath forward));
        Assert.Equal(B, forward);
    }

    [Fact]
    public void VisitingAfterGoingBackDropsTheForwardBranch()
    {
        var history = new NavigationHistory();
        history.Visit(A);
        history.Visit(B);
        history.TryBack(out _);
        history.Visit(C);

        Assert.False(history.TryForward(out _));
        Assert.True(history.TryBack(out VfsPath back));
        Assert.Equal(A, back);
    }

    [Fact]
    public void RevisitingTheCurrentPathIsNotAStep()
    {
        var history = new NavigationHistory();
        history.Visit(A);
        history.Visit(A);

        Assert.False(history.TryBack(out _));
    }

    [Fact]
    public void HistoryIsBounded()
    {
        var history = new NavigationHistory(capacity: 3);
        for (int i = 0; i < 10; i++)
        {
            history.Visit(VfsPath.Local($"/{i}"));
        }

        int steps = 0;
        while (history.TryBack(out _))
        {
            steps++;
        }

        Assert.Equal(2, steps);
    }
}
