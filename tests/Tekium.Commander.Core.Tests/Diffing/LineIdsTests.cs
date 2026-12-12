using Tekium.Commander.Core.Diffing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Diffing;

public sealed class LineIdsTests
{
    [Fact]
    public void EqualLinesGetTheSameIdOnEitherSide()
    {
        var ids = new LineIds();

        int a = ids.Of("hello", cut: false);
        int b = ids.Of("world", cut: false);
        int again = ids.Of("hello".AsSpan(), cut: false);

        Assert.Equal(a, again);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void CaseAndSpacesCount()
    {
        var ids = new LineIds();

        Assert.NotEqual(ids.Of("Hello", cut: false), ids.Of("hello", cut: false));
        Assert.NotEqual(ids.Of("a b", cut: false), ids.Of("a  b", cut: false));
        Assert.NotEqual(ids.Of("", cut: false), ids.Of(" ", cut: false));
    }

    [Fact]
    public void ACutLineIsEqualToNothing()
    {
        // Two lines cut at the same length may differ past the cut: never call them equal.
        var ids = new LineIds();

        Assert.NotEqual(ids.Of("long", cut: true), ids.Of("long", cut: true));
        Assert.NotEqual(ids.Of("long", cut: true), ids.Of("long", cut: false));
    }

    [Fact]
    public void TheHashIsStableAcrossRuns() =>
        Assert.Equal(0xcbf29ce484222325UL, LineIds.Hash(ReadOnlySpan<char>.Empty));
}
