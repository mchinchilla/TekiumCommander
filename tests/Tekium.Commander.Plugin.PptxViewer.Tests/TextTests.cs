using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;
using static Tekium.Commander.Plugin.PptxViewer.Tests.Decks;

namespace Tekium.Commander.Plugin.PptxViewer.Tests;

/// <summary>Text in shapes: numbering, fields, fitting, links (docs/adr/0040 §3).</summary>
public sealed class TextTests
{
    [Fact]
    public void AutomaticNumbersCountUpAndStartWhereTheyAreTold()
    {
        string numbered = string.Concat(Enumerable.Repeat(PptxBytes.Paragraph("Step", paragraphProperties: "<a:pPr><a:buAutoNum type=\"arabicPeriod\"/></a:pPr>"), 3)) +
            PptxBytes.Paragraph("Option", paragraphProperties: "<a:pPr><a:buAutoNum type=\"alphaLcParenR\" startAt=\"3\"/></a:pPr>");

        IReadOnlyList<DocumentParagraph> paragraphs = Text(Single(PptxBytes.Slide(Shape(numbered)))).Paragraphs;

        Assert.Equal(["1.", "2.", "3.", "c)"], paragraphs.Select(paragraph => paragraph.ListMarker));
    }

    [Theory]
    [InlineData(4, "romanUcPeriod", "IV.")]
    [InlineData(9, "romanLcParenBoth", "(ix)")]
    [InlineData(27, "alphaUcPeriod", "AA.")]
    [InlineData(12, "arabicPlain", "12")]
    public void NumbersAreWrittenInTheirScheme(int value, string scheme, string expected) =>
        Assert.Equal(expected, TextBodyReader.Number(value, scheme));

    [Fact]
    public void ABulletInASymbolFontIsTheCharacterItLooksLike()
    {
        string bulleted = PptxBytes.Paragraph("Tick", paragraphProperties: "<a:pPr><a:buFont typeface=\"Wingdings\"/><a:buChar char=\"\"/></a:pPr>");

        Assert.Equal("✓", Text(Single(PptxBytes.Slide(Shape(bulleted)))).Paragraphs[0].ListMarker);
    }

    [Fact]
    public void ShrunkTextIsShownAsTheProgramShrankIt()
    {
        string fitted = "<a:bodyPr><a:normAutofit fontScale=\"50000\" lnSpcReduction=\"20000\"/></a:bodyPr><a:lstStyle/>" +
            PptxBytes.Paragraph("Shrunk", runProperties: "sz=\"2000\"");

        DocumentParagraph paragraph = Text(Single(PptxBytes.Slide(Shape(fitted)))).Paragraphs[0];

        Assert.Equal(10, paragraph.Runs[0].Size);
        Assert.Equal(0.8, paragraph.LineSpacing!.Value, 9);
    }

    [Fact]
    public void ASlideNumberFieldIsTheSlidesNumber()
    {
        string field = "<a:p><a:fld id=\"{B6F15528-21DE-4FAA-801E-634DDDAF4B2B}\" type=\"slidenum\"><a:rPr lang=\"en-US\"/><a:t>‹#›</a:t></a:fld></a:p>";
        byte[] deck = PptxBytes.Presentation([new PptxSlide(string.Empty), new PptxSlide(Shape(field))]);

        Assert.Equal("2", Plain(Text(Read(deck).Slides[1].Elements[0])));
    }

    [Fact]
    public void CapitalsAndBreaksAreWrittenOut()
    {
        string text = "<a:p><a:r><a:rPr lang=\"en-US\" cap=\"all\"/><a:t>shout</a:t></a:r><a:br><a:rPr lang=\"en-US\"/></a:br><a:r><a:rPr lang=\"en-US\"/><a:t>quiet</a:t></a:r></a:p>";

        Assert.Equal("SHOUT\nquiet", Plain(Text(Single(PptxBytes.Slide(Shape(text))))));
    }

    [Fact]
    public void ALinkIsUnderlinedInTheSchemesLinkColour()
    {
        string linked = "<a:p><a:r><a:rPr lang=\"en-US\"><a:hlinkClick r:id=\"rIdLink\"/></a:rPr><a:t>Site</a:t></a:r></a:p>";
        byte[] deck = PptxBytes.Presentation([new PptxSlide(Shape(linked)) { Relationships = [("rIdLink", Types + "/hyperlink", "https://example.com/")] }]);

        DocumentRun run = Text(Single(deck)).Paragraphs[0].Runs[0];

        Assert.Equal(("https://example.com/", RunStyle.Underline, 0x0000FFu), (run.Link, run.Style, run.Color));
    }

    [Fact]
    public void TheBodysInsetsAnchorAndDirectionAreKept()
    {
        string body = "<a:bodyPr lIns=\"0\" tIns=\"127000\" anchor=\"b\" vert=\"vert270\" wrap=\"none\"/><a:lstStyle/>" + PptxBytes.Paragraph("Up");

        SlideText text = Text(Single(PptxBytes.Slide(Shape(body))));

        Assert.Equal((0, 10, 7.2, 3.6), (text.Insets.Left, text.Insets.Top, text.Insets.Right, text.Insets.Bottom));
        Assert.Equal((SlideTextAnchor.Bottom, 270, false), (text.Anchor, text.Rotation, text.Wrap));
    }

    [Fact]
    public void ParagraphSpacingInPointsAndInLines()
    {
        string spaced = "<a:p><a:pPr><a:lnSpc><a:spcPct val=\"150000\"/></a:lnSpc><a:spcBef><a:spcPts val=\"600\"/></a:spcBef></a:pPr>" +
            "<a:r><a:rPr lang=\"en-US\" sz=\"1000\"/><a:t>Airy</a:t></a:r></a:p>";

        DocumentParagraph paragraph = Text(Single(PptxBytes.Slide(Shape(spaced)))).Paragraphs[0];

        Assert.Equal((1.5, 6.0), (paragraph.LineSpacing, paragraph.SpaceBefore));
    }

    [Fact]
    public void AShapeWithNeitherTextNorInkIsLeftOut() =>
        Assert.Empty(Elements(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, properties: "<a:noFill/><a:ln><a:noFill/></a:ln>", text: "<a:p/>"))));

    private static string Shape(string text) => PptxBytes.Shape(4, 0, 0, 1270000, 635000, text: text);
}
