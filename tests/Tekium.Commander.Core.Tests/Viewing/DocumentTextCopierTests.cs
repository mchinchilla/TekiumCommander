using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Viewing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Viewing;

/// <summary>What a selection across a formatted document copies (docs/adr/0068).</summary>
public sealed class DocumentTextCopierTests
{
    private static readonly DocumentImage Picture = new(null, ReadOnlyMemory<byte>.Empty, 10, 10);

    [Fact]
    public void FromOneParagraphToAnother() =>
        Assert.Equal("ond\n\nfir", Copy([P("second"), Picture, P(""), P("first")], new(0, 0, 3), new(3, 0, 3)));

    [Fact]
    public void ALineBrokenInsideAParagraphIsTheSystemsBreak() =>
        Assert.Equal("a\r\nb", Copy([P("a\nb")], default, DocumentPlace.End, "\r\n"));

    [Fact]
    public void ListMarkersComeWithWholeItemsButNotWithAPieceOfOne()
    {
        DocumentBlock[] list = [P("intro"), P("one", "1."), P("two", "2."), P("bare", ""), P("three", "3.")];

        Assert.Equal("ro\n1. one\n2. two\nbare\n", Copy(list, new(0, 0, 3), new(4, 0, 0)));
        Assert.Equal("ne\n2. t", Copy(list, new(1, 0, 1), new(2, 0, 1)));
        Assert.Equal("one", Copy(list, new(1, 0, 0), new(1, 0, 3)));
    }

    [Fact]
    public void ATableIsTabsAndLines()
    {
        DocumentBlock[] blocks = [P("before"), Table([["a", "b"], ["c", "d"]]), P("after")];

        Assert.Equal("before\na\tb\nc\td\nafter", Copy(blocks, default, DocumentPlace.End));
        Assert.Equal("a\tb", Copy(blocks, new(1, 0, 0), new(1, 1, 1)));
        // From "b" to "c": each stays in its column.
        Assert.Equal("\tb\nc", Copy(blocks, new(1, 1, 0), new(1, 2, 1)));
        // Along one row there is nothing to line up with.
        Assert.Equal("d", Copy(blocks, new(1, 3, 0), new(1, 3, 1)));
    }

    [Fact]
    public void WithinACellItIsPlainTextAndAcrossCellsItsLinesStayInIt()
    {
        var cell = new DocumentTableCell([P("say \"x\""), P("more")], 1);
        DocumentBlock[] blocks = [new DocumentTable([], [new DocumentTableRow([cell, Cell("b")])])];

        Assert.Equal("say \"x\"\nmore", Copy(blocks, default, new(0, 1, 4)));
        Assert.Equal("\"say \"\"x\"\"\nmore\"\tb", Copy(blocks, default, DocumentPlace.End));
    }

    [Fact]
    public void AWideCellLeavesTheColumnsItCoversBlank()
    {
        DocumentBlock[] blocks =
        [
            new DocumentTable([], [new DocumentTableRow([new DocumentTableCell([P("wide")], 2), Cell("c")]), new DocumentTableRow([Cell("1"), Cell("2"), Cell("3")])]),
        ];

        Assert.Equal("wide\t\tc\n1\t2\t3", Copy(blocks, default, DocumentPlace.End));
    }

    [Fact]
    public void ATableOfOneColumnIsPlainLines()
    {
        // How a block of code or a quote comes: a frame, not data. Quotes and tabs in it are its own.
        DocumentBlock[] blocks = [P("run:"), Table([["if (\"a\")\n\tb();"], ["c();"]]), P("done")];

        Assert.Equal("run:\nif (\"a\")\n\tb();\nc();\ndone", Copy(blocks, default, DocumentPlace.End));
    }

    [Fact]
    public void ALongTableInStretchesIsOneTable()
    {
        DocumentBlock table = Table([["a", "b"], ["c", "d"]]);
        DocumentItem[] items = [new(table, 0, 1) { Index = 0 }, new(table, 1, 1) { Index = 1 }];

        Assert.Equal("\tb\nc\td", DocumentTextCopier.Copy(items, new(new(0, 1, 0), DocumentPlace.End), "\n", 100));
    }

    [Fact]
    public void PastTheLimitNothingIsCopied()
    {
        Assert.Null(Copy([P("abc"), P("def")], default, DocumentPlace.End, limit: 6));
        Assert.Equal("abc\ndef", Copy([P("abc"), P("def")], default, DocumentPlace.End, limit: 7));
        Assert.Null(Copy([Table([["abc", "def"]])], default, DocumentPlace.End, limit: 6));
    }

    [Theory]
    [InlineData(0, 0, false, 0, 0)]
    [InlineData(1, 0, true, 2, 5)]
    [InlineData(1, 1, true, 0, 5)]
    [InlineData(2, 0, true, 0, 3)]
    [InlineData(2, 1, false, 0, 0)]
    public void WhatASelectionTakesOfEachParagraph(int item, int paragraph, bool reached, int start, int end)
    {
        var backwards = new DocumentSelection(new(2, 0, 3), new(1, 0, 2));

        Assert.Equal(reached, backwards.TryRange(item, paragraph, 5, out int from, out int to));
        Assert.Equal((start, end), (from, to));
    }

    private static string? Copy(DocumentBlock[] blocks, DocumentPlace from, DocumentPlace to, string lineBreak = "\n", int limit = 1000)
    {
        var items = new List<DocumentItem>();
        foreach (DocumentBlock block in blocks)
        {
            items.Add(new DocumentItem(block, 0, block.Value is DocumentTable table ? table.Rows.Count : 0) { Index = items.Count });
        }

        return DocumentTextCopier.Copy(items, new DocumentSelection(from, to), lineBreak, limit);
    }

    /// <summary>In two runs: the text is one.</summary>
    private static DocumentParagraph P(string text, string? marker = null) =>
        new([new DocumentRun(text[..(text.Length / 2)], default, 0, null), new DocumentRun(text[(text.Length / 2)..], default, 0, null)], default) { ListMarker = marker };

    private static DocumentTableCell Cell(string text) => new([P(text)], 1);

    private static DocumentTable Table(string[][] rows) =>
        new([], [.. rows.Select(row => new DocumentTableRow([.. row.Select(Cell)]))]);
}
