using Tekium.Commander.Core.Sheets;
using Xunit;

namespace Tekium.Commander.Core.Tests.Sheets;

public sealed class SheetAxisTests
{
    [Fact]
    public void WithoutOwnSizesEveryLineIsTheDefault()
    {
        var axis = new SheetAxis(10, [], 100);

        Assert.Equal(0, axis.Start(0));
        Assert.Equal(250, axis.Start(25));
        Assert.Equal(1000, axis.Length);
        Assert.Equal(25, axis.IndexAt(255));
        Assert.Equal(10, axis.Size(3));
    }

    [Fact]
    public void OwnSizesMoveWhatComesAfter()
    {
        // Lines 2-4 are 30 wide, line 7 hidden.
        var axis = new SheetAxis(10, [new AxisSpan(2, 4, 30), new AxisSpan(7, 7, 0)], 10);

        Assert.Equal(20, axis.Start(2));
        Assert.Equal(50, axis.Start(3));
        Assert.Equal(110, axis.Start(5));
        Assert.Equal(130, axis.Start(7));
        Assert.Equal(130, axis.Start(8));
        Assert.Equal(150, axis.Length);
        Assert.Equal(0, axis.Size(7));
        Assert.Equal(30, axis.Size(4));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(19.9, 1)]
    [InlineData(20, 2)]
    [InlineData(79, 3)]
    [InlineData(110, 5)]
    [InlineData(130, 8)]
    [InlineData(149, 9)]
    [InlineData(5000, 495)]
    [InlineData(-3, 0)]
    public void ItFindsTheLineAtAnOffset(double offset, int index)
    {
        var axis = new SheetAxis(10, [new AxisSpan(2, 4, 30), new AxisSpan(7, 7, 0)], 10);

        Assert.Equal(index, axis.IndexAt(offset));
    }

    [Fact]
    public void ItKeepsGoingPastTheLastLine()
    {
        // The grid fills the window past the data: lines beyond the count take the default.
        var axis = new SheetAxis(10, [new AxisSpan(0, 0, 50)], 3);

        Assert.Equal(90, axis.Start(5));
        Assert.Equal(5, axis.IndexAt(95));
    }

    [Fact]
    public void AMillionRowsCostWhatTheirOwnSizesCost()
    {
        var axis = new SheetAxis(15, [new AxisSpan(999_998, 999_998, 100)], 1_048_576);

        Assert.Equal(15 * 999_999.0 + 85, axis.Start(999_999));
        Assert.Equal(999_998, axis.IndexAt(15 * 999_998.0 + 50));
    }
}
