using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Viewing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Viewing;

/// <summary>A presentation's text as the rows a selection goes over (docs/adr/0068).</summary>
public sealed class SlideTextsTests
{
    [Fact]
    public void BoxesAreCopiedInTheFilesOrderAParagraphALine()
    {
        SlideText title = Text(P("Title"));
        SlideText body = Text(P("one", "•"), P("say \"x\"\ty"));
        var texts = new SlideTexts([Slide(title, new SlideObject(SlideObjectKind.Chart), body), Slide(Text(P("next")))]);

        Assert.Equal("Title\n• one\nsay \"x\"\ty\nnext", Copy(texts, default, DocumentPlace.End));
        Assert.True(texts.TryFind(0, body, out int item, out int paragraph));
        Assert.Equal((1, 0), (item, paragraph));
        Assert.False(texts.TryFind(1, body, out _, out _));
    }

    [Fact]
    public void ABoxWithoutTextIsNotThere()
    {
        SlideText empty = Text(P(""));
        SlideText words = Text(P("words"));
        var texts = new SlideTexts([Slide(empty, words)]);

        Assert.False(texts.TryFind(0, empty, out _, out _));
        Assert.Equal("words", Copy(texts, default, DocumentPlace.End));
    }

    [Fact]
    public void TheSameTextOnTwoSlidesAndTwoAlikeAreEachTheirOwn()
    {
        // A master's text is one object on every slide; two boxes that say the same are equal records.
        SlideText shared = Text(P("Company"));
        SlideText twin = shared with { };
        var texts = new SlideTexts([Slide(shared, twin), Slide(shared)]);

        Assert.True(texts.TryFind(0, shared, out int first, out _));
        Assert.True(texts.TryFind(0, twin, out int second, out _));
        Assert.True(texts.TryFind(1, shared, out int third, out _));
        Assert.Equal((0, 1, 2), (first, second, third));
    }

    [Fact]
    public void ATableKeepsItsColumnsWhereAMergeCoversThem()
    {
        SlideTableCell last = Cell("z", 2);
        var table = new SlideTable([10, 10, 10],
        [
            new SlideTableRow(1, [Cell("wide", 0, span: 2), Cell("c", 2)]),
            new SlideTableRow(1, [Cell("tall", 0, rows: 2), Cell("b", 1), Cell("c", 2)]),
            new SlideTableRow(1, [Cell("", 1), last]),
        ]);
        var texts = new SlideTexts([Slide(table)]);

        Assert.Equal("wide\t\tc\ntall\tb\tc\n\t\tz", Copy(texts, default, DocumentPlace.End));

        // The number a cell's text is found by is the one the copy goes by.
        Assert.True(texts.TryFind(0, last.Text, out int item, out int paragraph));
        Assert.Equal("z", Copy(texts, new(item, paragraph, 0), new(item, paragraph, 1)));
        Assert.Equal(6, paragraph);
    }

    [Fact]
    public void TheEndOfASlideWithoutTextIsTheEndOfTheTextBefore()
    {
        var texts = new SlideTexts([Slide(), Slide(Text(P("one")), Text(P("two"), P("last"))), Slide(), Slide(Text(P("x")))]);

        Assert.Equal(default, texts.EndOf(0));
        Assert.Equal(new DocumentPlace(1, 1, 4), texts.EndOf(1));
        Assert.Equal(new DocumentPlace(1, 1, 4), texts.EndOf(2));
        Assert.Equal(new DocumentPlace(2, 0, 1), texts.EndOf(3));
    }

    [Fact]
    public void WithoutAnyTextThereIsNothingToSelect()
    {
        var texts = new SlideTexts([Slide(new SlideTable([1], [new SlideTableRow(1, [Cell("", 0)])])), Slide()]);

        Assert.Empty(texts.Items);
        Assert.Equal(default, texts.EndOf(1));
        Assert.Equal(string.Empty, Copy(texts, default, DocumentPlace.End));
    }

    private static string? Copy(SlideTexts texts, DocumentPlace from, DocumentPlace to) =>
        DocumentTextCopier.Copy(texts.Items, new DocumentSelection(from, to), "\n", 1000);

    private static Slide Slide(params SlideContent[] contents) =>
        new(null, [.. contents.Select(content => new SlideElement(0, 0, 10, 10) { Content = content }), new SlideElement(0, 0, 1, 1)]);

    private static SlideText Text(params DocumentParagraph[] paragraphs) => new(paragraphs);

    private static SlideTableCell Cell(string text, int column, int span = 1, int rows = 1) => new(Text(P(text)), column, span, rows);

    private static DocumentParagraph P(string text, string? marker = null) =>
        new([new DocumentRun(text, RunStyle.None, 12, null)], ParagraphAlignment.Start) { ListMarker = marker };
}
