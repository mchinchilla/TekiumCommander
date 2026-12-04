using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;
using static Tekium.Commander.Plugin.PptxViewer.Tests.Decks;

namespace Tekium.Commander.Plugin.PptxViewer.Tests;

/// <summary>What a slide takes from its layout, its master and its theme (docs/adr/0040 §3).</summary>
public sealed class InheritanceTests
{
    private const string Filled = "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill>";

    [Fact]
    public void ATitlePlaceholderTakesItsPlaceAndFormattingFromTheMaster()
    {
        SlideElement title = Single(PptxBytes.Slide(PptxBytes.Placeholder(2, "title", null, "Hello")));

        Assert.Equal((36, 648, 90), (title.X, title.Width, title.Height));
        Assert.Equal(21.625, title.Y, 3);
        SlideText text = Text(title);
        Assert.Equal(SlideTextAnchor.Center, text.Anchor);
        Assert.Equal(ParagraphAlignment.Center, text.Paragraphs[0].Alignment);
        Assert.Equal(new DocumentRun("Hello", RunStyle.None, 44, 0x000000), text.Paragraphs[0].Runs[0]);
    }

    [Fact]
    public void AContentPlaceholderFindsTheLayoutsByIndexAndTheMastersBodyByKind()
    {
        string body = PptxBytes.Body(PptxBytes.Paragraph("Point") + PptxBytes.Paragraph("Detail", paragraphProperties: "<a:pPr lvl=\"1\"/>"));
        string placeholder = PptxBytes.Placeholder(3, null, 1, null).Replace("</p:spPr>", "</p:spPr>" + body, StringComparison.Ordinal);

        SlideElement content = Single(PptxBytes.Slide(placeholder));

        Assert.Equal((36, 126), (content.X, content.Y));
        IReadOnlyList<DocumentParagraph> paragraphs = Text(content).Paragraphs;
        Assert.Equal(("•", 32.0, 27.0, -27.0), (paragraphs[0].ListMarker, paragraphs[0].Runs[0].Size, paragraphs[0].Indent ?? 0, paragraphs[0].FirstLineIndent));
        Assert.Equal(("–", 28.0, 58.5, 1), (paragraphs[1].ListMarker, paragraphs[1].Runs[0].Size, paragraphs[1].Indent ?? 0, paragraphs[1].ListLevel));
    }

    [Fact]
    public void TheLayoutsListStyleIsOverTheMastersAndTheSlidesOwnOverBoth()
    {
        string layout = PptxBytes.LayoutShapes.Replace(
            "<p:ph idx=\"1\"/></p:nvPr></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/>",
            "<p:ph idx=\"1\"/></p:nvPr></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:lstStyle><a:lvl1pPr><a:defRPr sz=\"2000\" b=\"1\"/></a:lvl1pPr></a:lstStyle>",
            StringComparison.Ordinal);
        string slide =
            PptxBytes.Placeholder(3, null, 1, "From the layout") +
            PptxBytes.Placeholder(4, null, 1, PptxBytes.Paragraph("Own size", runProperties: "sz=\"1200\""));

        IReadOnlyList<SlideElement> elements = Elements(PptxBytes.Presentation([new PptxSlide(slide)], layoutShapes: layout));

        Assert.Equal((20.0, RunStyle.Bold), (Text(elements[0]).Paragraphs[0].Runs[0].Size, Text(elements[0]).Paragraphs[0].Runs[0].Style));
        Assert.Equal((12.0, RunStyle.Bold), (Text(elements[1]).Paragraphs[0].Runs[0].Size, Text(elements[1]).Paragraphs[0].Runs[0].Style));
    }

    [Fact]
    public void ASlidesOwnBoundsAreOverItsPlaceholders()
    {
        string own = "<a:xfrm><a:off x=\"127000\" y=\"254000\"/><a:ext cx=\"1270000\" cy=\"635000\"/></a:xfrm>";

        SlideElement title = Single(PptxBytes.Slide(PptxBytes.Placeholder(2, "title", null, "Moved", own)));

        Assert.Equal((10, 20, 100, 50), (title.X, title.Y, title.Width, title.Height));
    }

    [Fact]
    public void TemplatePlaceholdersAndEmptyOnesAreNotDrawn()
    {
        string slide = PptxBytes.Placeholder(2, "title", null, "<a:p><a:endParaRPr lang=\"en-US\"/></a:p>", Filled.Replace("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>", string.Empty, StringComparison.Ordinal));

        Assert.Empty(Elements(PptxBytes.Slide(slide)));
    }

    [Fact]
    public void TheMastersAndLayoutsOwnShapesAreDrawnBehindTheSlides()
    {
        byte[] deck = PptxBytes.Presentation(
            [new PptxSlide(PptxBytes.Shape(6, 0, 0, 127000, 127000, Filled))],
            masterShapes: PptxBytes.MasterShapes + PptxBytes.Shape(4, 0, 0, 1270000, 127000, Filled),
            layoutShapes: PptxBytes.LayoutShapes + PptxBytes.Shape(5, 0, 0, 635000, 127000, Filled));

        Assert.Equal([100.0, 50, 10], Elements(deck).Select(element => element.Width));
    }

    [Fact]
    public void ALayoutCanHideTheMastersShapesAndASlideBoth()
    {
        string master = PptxBytes.MasterShapes + PptxBytes.Shape(4, 0, 0, 1270000, 127000, Filled);
        string layout = PptxBytes.LayoutShapes + PptxBytes.Shape(5, 0, 0, 635000, 127000, Filled);

        byte[] hiddenByLayout = PptxBytes.Presentation([new PptxSlide(string.Empty)], master, layout, layoutAttributes: "showMasterSp=\"0\"");
        byte[] hiddenBySlide = PptxBytes.Presentation([new PptxSlide(string.Empty) { Attributes = "showMasterSp=\"0\"" }], master, layout);

        Assert.Equal([50.0], Elements(hiddenByLayout).Select(element => element.Width));
        Assert.Empty(Elements(hiddenBySlide));
    }

    [Fact]
    public void SchemeColoursGoThroughTheMastersMapToTheTheme()
    {
        string accent = "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill>";

        SlideElement shape = Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, accent, text: "Ink")));

        Assert.Equal(0xFF4F81BD, Solid(shape.Fill));
        Assert.Equal(0x000000u, Text(shape).Paragraphs[0].Runs[0].Color);
    }

    [Fact]
    public void ASlideCanMapTheSchemeOverAndItsBackgroundFollows()
    {
        const string Inverted =
            "<p:clrMapOvr><a:overrideClrMapping bg1=\"dk1\" tx1=\"lt1\" bg2=\"dk2\" tx2=\"lt2\" accent1=\"accent1\" accent2=\"accent2\" " +
            "accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/></p:clrMapOvr>";

        Slide slide = Read(PptxBytes.Presentation([new PptxSlide(PptxBytes.Shape(4, 0, 0, 127000, 127000, text: "Light")) { ColorMapOverride = Inverted }])).Slides[0];

        Assert.Equal(0xFF000000, Solid(slide.Background));
        Assert.Equal(0xFFFFFFu, Text(slide.Elements[0]).Paragraphs[0].Runs[0].Color);
    }

    [Fact]
    public void AShapesStyleTakesTheThemesFillLineAndTextColour()
    {
        const string Style =
            "<p:style><a:lnRef idx=\"2\"><a:schemeClr val=\"accent1\"/></a:lnRef><a:fillRef idx=\"1\"><a:schemeClr val=\"accent2\"/></a:fillRef>" +
            "<a:effectRef idx=\"0\"><a:schemeClr val=\"accent1\"/></a:effectRef><a:fontRef idx=\"minor\"><a:schemeClr val=\"lt1\"/></a:fontRef></p:style>";

        SlideElement shape = Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, text: "Styled", style: Style)));

        Assert.Equal(0xFFC0504D, Solid(shape.Fill));
        Assert.Equal((0xFF4F81BD, 2.0), (shape.Outline?.Color, shape.Outline?.Width));
        Assert.Equal(0xFFFFFFu, Text(shape).Paragraphs[0].Runs[0].Color);
    }

    [Fact]
    public void AShapesStyleColoursItsTextOverThePresentationsDefaultButUnderTheTextsOwn()
    {
        // As presentation programs write it: every level's text in the scheme's text colour.
        const string Defaults =
            "<p:defaultTextStyle><a:lvl1pPr><a:defRPr sz=\"1800\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill></a:defRPr></a:lvl1pPr></p:defaultTextStyle>";
        const string Style =
            "<p:style><a:lnRef idx=\"0\"><a:schemeClr val=\"accent1\"/></a:lnRef><a:fillRef idx=\"1\"><a:schemeClr val=\"accent1\"/></a:fillRef>" +
            "<a:effectRef idx=\"0\"><a:schemeClr val=\"accent1\"/></a:effectRef><a:fontRef idx=\"minor\"><a:schemeClr val=\"lt1\"/></a:fontRef></p:style>";
        string text = PptxBytes.Paragraph("Styled") +
            "<a:p><a:r><a:rPr lang=\"en-US\"><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill></a:rPr><a:t>Own</a:t></a:r></a:p>";

        byte[] deck = PptxBytes.Presentation([new PptxSlide(PptxBytes.Shape(4, 0, 0, 127000, 127000, text: text, style: Style))], defaultTextStyle: Defaults);

        IReadOnlyList<DocumentParagraph> paragraphs = Text(Single(deck)).Paragraphs;
        Assert.Equal([0xFFFFFFu, 0xFF0000u], paragraphs.Select(paragraph => paragraph.Runs[0].Color));
        Assert.Equal(18, paragraphs[0].Runs[0].Size);
    }

    [Fact]
    public void TheBackgroundIsTheSlidesTheLayoutsOrTheMasters()
    {
        const string Own = "<p:bg><p:bgPr><a:solidFill><a:srgbClr val=\"123456\"/></a:solidFill><a:effectLst/></p:bgPr></p:bg>";
        const string Layout = "<p:bg><p:bgRef idx=\"1002\"><a:schemeClr val=\"accent2\"/></p:bgRef></p:bg>";

        Assert.Equal(0xFF123456, Solid(Read(PptxBytes.Presentation([new PptxSlide(string.Empty) { Background = Own }], layoutBackground: Layout)).Slides[0].Background));
        Assert.Equal(0xFFFFFFFF, Solid(Read(PptxBytes.Slide(string.Empty)).Slides[0].Background));

        GradientFill gradient = Assert.IsType<GradientFill>(Read(PptxBytes.Presentation([new PptxSlide(string.Empty)], layoutBackground: Layout)).Slides[0].Background?.Value);
        Assert.True(gradient.Radial);
        Assert.Equal([0xFFC0504D, gradient.Stops[1].Color], gradient.Stops.Select(stop => stop.Color));
        Assert.NotEqual(0xFFC0504D, gradient.Stops[1].Color);
    }

    [Fact]
    public void ThemeFontsAreResolvedAndAMonospacedOneIsMarked()
    {
        string run = "<a:p><a:r><a:rPr lang=\"en-US\"><a:latin typeface=\"+mn-lt\"/></a:rPr><a:t>code</a:t></a:r>" +
            "<a:r><a:rPr lang=\"en-US\"><a:latin typeface=\"+mj-lt\"/></a:rPr><a:t>prose</a:t></a:r></a:p>";

        IReadOnlyList<DocumentRun> runs = Text(Single(PptxBytes.Slide(PptxBytes.Shape(4, 0, 0, 127000, 127000, text: run)))).Paragraphs[0].Runs;

        Assert.Equal([RunStyle.Monospace, RunStyle.None], runs.Select(r => r.Style));
    }
}
