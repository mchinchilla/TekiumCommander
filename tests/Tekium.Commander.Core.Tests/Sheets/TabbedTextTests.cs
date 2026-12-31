using Tekium.Commander.Core.Sheets;
using Xunit;

namespace Tekium.Commander.Core.Tests.Sheets;

/// <summary>Cells as the text a spreadsheet pastes back into cells (docs/adr/0068).</summary>
public sealed class TabbedTextTests
{
    [Fact]
    public void CellsAreSeparatedByTabsAndRowsByBreaks()
    {
        var text = new TabbedText("\r\n", 100);
        text.StartRow();
        text.Add("a");
        text.Add("");
        text.Add("c");
        text.StartRow();
        text.Add("d");

        Assert.Equal("a\t\tc\r\nd", text.ToString());
    }

    [Theory]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("a\tb", "\"a\tb\"")]
    [InlineData("6\" pipe", "\"6\"\" pipe\"")]
    [InlineData("plain, text", "plain, text")]
    public void ACellThatWouldBreakTheGridIsQuoted(string cell, string expected)
    {
        var text = new TabbedText("\n", 100);
        text.StartRow();
        text.Add(cell);

        Assert.Equal(expected, text.ToString());
    }

    [Fact]
    public void PastTheLimitItTakesNoMore()
    {
        var text = new TabbedText("\n", 3);
        text.StartRow();

        Assert.True(text.Add("a"));
        Assert.True(text.Add("b"));
        Assert.False(text.Add(""));
    }
}
