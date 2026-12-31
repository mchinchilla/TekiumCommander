using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>From a point on a page to a place in its text, and back to what to mark (docs/adr/0068).</summary>
public sealed class PageTextMapTests
{
    // Two columns: "one two" and a short "ab" under it at the left; "right" beside the first line. 10 pt a character.
    private static readonly PageTextMap Map = new(Page(("one two", 0, 100), ("ab", 0, 114), ("right", 300, 100)));

    [Theory]
    [InlineData(1, 105, 0)]
    [InlineData(9, 105, 1)]        // past the middle of a character: after it
    [InlineData(-50, 105, 0)]
    [InlineData(150, 105, 7)]      // past the end of the line: its end
    [InlineData(150, 119, 11)]     // the same beside the short one
    [InlineData(290, 105, 13)]     // nearer the other column
    [InlineData(312, 111, 14)]     // just under it, between lines: still that column
    [InlineData(5, 0, 0)]          // above everything
    [InlineData(18, 900, 11)]      // below everything
    public void ThePlaceNearestToAPoint(float x, float y, int expected) => Assert.Equal(expected, Map.CaretAt(x, y));

    [Theory]
    [InlineData(5, 105, true)]
    [InlineData(150, 105, false)]
    [InlineData(5, 500, false)]
    public void WhetherAPointIsOverText(float x, float y, bool expected) => Assert.Equal(expected, Map.IsOverText(x, y));

    [Fact]
    public void ARangeIsMarkedByWholeLines()
    {
        // From the second character to the first of the next line: as high as each line, whatever its letters.
        Assert.Equal([new PageTextBox(10, 100, 70, 110), new PageTextBox(0, 114, 10, 124)], Map.BoxesOf(1, 10));
        Assert.Empty(Map.BoxesOf(3, 3));
    }

    [Fact]
    public void TheWordAndTheLineAtAPlace()
    {
        Assert.Equal(new TextMatch(4, 3), Map.WordAt(45, 105));
        Assert.Equal(new TextMatch(0, 7), Map.LineAt(45, 105));
        Assert.Equal(new TextMatch(9, 2), Map.LineAt(5, 119));
    }

    [Fact]
    public void SmallSignsStayOnTheirLine()
    {
        // As ink goes: a quote up high, "a", a comma that mostly hangs below the line, "b"; and a quote starting the next.
        var map = new PageTextMap(new PageText("'a,b\r\n'c", new[]
        {
            new PageTextBox(0, 0, 2, 3), new PageTextBox(4, 3, 10, 10), new PageTextBox(12, 9, 14, 12), new PageTextBox(22, 0, 28, 10),
            default, default,
            new PageTextBox(0, 14, 2, 17), new PageTextBox(4, 17, 10, 24),
        }));

        Assert.Equal(new TextMatch(0, 4), map.LineAt(25, 5));
        Assert.Equal([new PageTextBox(0, 0, 28, 12), new PageTextBox(0, 14, 10, 24)], map.BoxesOf(0, int.MaxValue));
    }

    [Fact]
    public void ACharacterOfTwoUnitsIsNeverCut()
    {
        var box = new PageTextBox(0, 0, 10, 10);
        var map = new PageTextMap(new PageText("\U0001D49C", new[] { box, box }));

        Assert.Equal(0, map.CaretAt(1, 5));
        Assert.Equal(2, map.CaretAt(9, 5));
    }

    [Fact]
    public void InRightToLeftTextTheEndIsAtTheLeft()
    {
        // Alef drawn at the right, bet at its left.
        var map = new PageTextMap(new PageText("\u05D0\u05D1", new[] { new PageTextBox(10, 0, 20, 10), new PageTextBox(0, 0, 10, 10) }));

        Assert.Equal(0, map.CaretAt(19, 5));
        Assert.Equal(2, map.CaretAt(1, 5));
    }

    [Fact]
    public void APageWithNoTextHasOnePlace()
    {
        var map = new PageTextMap(new PageText("", ReadOnlyMemory<PageTextBox>.Empty));

        Assert.Equal(0, map.CaretAt(5, 5));
        Assert.Equal(new TextMatch(0, 0), map.WordAt(5, 5));
        Assert.False(map.IsOverText(5, 5));
    }

    /// <summary>Lines of characters 10 pt wide and high, with a break nobody draws between them.</summary>
    private static PageText Page(params (string Text, float X, float Y)[] lines)
    {
        var boxes = new List<PageTextBox>();
        foreach ((string text, float x, float y) in lines)
        {
            if (boxes.Count > 0)
            {
                boxes.AddRange([default, default]);
            }

            for (int i = 0; i < text.Length; i++)
            {
                boxes.Add(new PageTextBox(x + (i * 10), y, x + (i * 10) + 10, y + 10));
            }
        }

        return new PageText(string.Join("\r\n", lines.Select(line => line.Text)), boxes.ToArray());
    }
}
