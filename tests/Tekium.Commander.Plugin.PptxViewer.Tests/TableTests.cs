using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;
using static Tekium.Commander.Plugin.PptxViewer.Tests.Decks;

namespace Tekium.Commander.Plugin.PptxViewer.Tests;

/// <summary>Graphic frames: tables with their styles, diagrams, charts and pictures (docs/adr/0040 §3).</summary>
public sealed class TableTests
{
    private const string TableUri = "http://schemas.openxmlformats.org/drawingml/2006/table";

    [Fact]
    public void ATablesGridAndMergesAreKept()
    {
        SlideTable table = Table(PptxBytes.Slide(Frame(TableUri, Grid(string.Empty))));

        Assert.Equal([72.0, 72], table.ColumnWidths);
        Assert.Equal([2, 2, 1], table.Rows.Select(row => row.Cells.Count));
        Assert.Equal((2, 1), (table.Rows[2].Cells[0].ColumnSpan, table.Rows[2].Cells[0].RowSpan));
        Assert.Equal("merged", Plain(table.Rows[2].Cells[0].Text));
        Assert.Equal(20, table.Rows[0].Height);
    }

    [Fact]
    public void ATableWithNoStyleInTheFileHasTheProgramsDefaultHeaderAndBands()
    {
        SlideTable table = Table(PptxBytes.Slide(Frame(TableUri, Grid("firstRow=\"1\" bandRow=\"1\""))));

        SlideTableCell header = table.Rows[0].Cells[0];
        Assert.Equal(0xFF4F81BD, header.Fill);
        Assert.Equal((RunStyle.Bold, 0xFFFFFFu), (header.Text.Paragraphs[0].Runs[0].Style, header.Text.Paragraphs[0].Runs[0].Color));
        Assert.NotNull(table.Rows[1].Cells[0].Fill);
        Assert.NotEqual(table.Rows[1].Cells[0].Fill, table.Rows[2].Cells[0].Fill);
        Assert.Equal(RunStyle.None, table.Rows[1].Cells[0].Text.Paragraphs[0].Runs[0].Style);
    }

    [Fact]
    public void ATableTakesItsStyleFromTheFileAndACellsOwnFillIsOverIt()
    {
        const string Styles =
            "<a:tblStyleLst xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" def=\"{X}\"><a:tblStyle styleId=\"{RED}\" styleName=\"Red\">" +
            "<a:wholeTbl><a:tcStyle><a:fill><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill></a:fill></a:tcStyle></a:wholeTbl></a:tblStyle></a:tblStyleLst>";
        string grid = Grid(string.Empty, "<a:tableStyleId>{RED}</a:tableStyleId>")
            .Replace("<a:tcPr/></a:tc></a:tr>", "<a:tcPr><a:solidFill><a:srgbClr val=\"00FF00\"/></a:solidFill></a:tcPr></a:tc></a:tr>", StringComparison.Ordinal);

        SlideTable table = Table(PptxBytes.Presentation([new PptxSlide(Frame(TableUri, grid))], tableStyles: Styles));

        Assert.Equal([0xFFFF0000, 0xFF00FF00], table.Rows[0].Cells.Select(cell => cell.Fill));
    }

    [Fact]
    public void AChartIsMarkedForWhatItIs()
    {
        string chart = Frame("http://schemas.openxmlformats.org/drawingml/2006/chart",
            "<c:chart xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" r:id=\"rIdChart\"/>");

        SlideElement element = Single(PptxBytes.Slide(chart));

        Assert.Equal(new SlideObject(SlideObjectKind.Chart), element.Content?.Value);
        Assert.Equal((0, 0, 144, 1000000 / 12700.0), (element.X, element.Y, element.Width, element.Height));
    }

    [Fact]
    public void ADiagramIsDrawnAsTheProgramLaidItOutFromTheFramesCorner()
    {
        const string Data =
            "<dgm:dataModel xmlns:dgm=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
            "<dgm:extLst><a:ext uri=\"http://schemas.microsoft.com/office/drawing/2008/diagram\">" +
            "<dsp:dataModelExt xmlns:dsp=\"http://schemas.microsoft.com/office/drawing/2008/diagram\" relId=\"rIdDrawing\" minVer=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\"/>" +
            "</a:ext></dgm:extLst></dgm:dataModel>";
        const string Drawing =
            "<dsp:drawing xmlns:dsp=\"http://schemas.microsoft.com/office/drawing/2008/diagram\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" +
            "<dsp:spTree><dsp:nvGrpSpPr><dsp:cNvPr id=\"0\" name=\"\"/><dsp:cNvGrpSpPr/></dsp:nvGrpSpPr><dsp:grpSpPr/>" +
            "<dsp:sp modelId=\"{1}\"><dsp:nvSpPr><dsp:cNvPr id=\"0\" name=\"\"/><dsp:cNvSpPr/></dsp:nvSpPr>" +
            "<dsp:spPr><a:xfrm><a:off x=\"127000\" y=\"0\"/><a:ext cx=\"127000\" cy=\"127000\"/></a:xfrm><a:prstGeom prst=\"ellipse\"><a:avLst/></a:prstGeom>" +
            "<a:solidFill><a:srgbClr val=\"00FF00\"/></a:solidFill></dsp:spPr>" +
            "<dsp:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>Step</a:t></a:r></a:p></dsp:txBody></dsp:sp></dsp:spTree></dsp:drawing>";
        string frame = Frame("http://schemas.openxmlformats.org/drawingml/2006/diagram",
            "<dgm:relIds xmlns:dgm=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\" r:dm=\"rIdData\" r:lo=\"rIdLo\" r:qs=\"rIdQs\" r:cs=\"rIdCs\"/>",
            x: 254000, y: 254000);
        byte[] deck = PptxBytes.Presentation(
            [new PptxSlide(frame) { Relationships = [("rIdData", Types + "/diagramData", "../diagrams/data1.xml"), ("rIdDrawing", "http://schemas.microsoft.com/office/2007/relationships/diagramDrawing", "../diagrams/drawing1.xml")] }],
            parts: [("ppt/diagrams/data1.xml", System.Text.Encoding.UTF8.GetBytes(Data)), ("ppt/diagrams/drawing1.xml", System.Text.Encoding.UTF8.GetBytes(Drawing))]);

        SlideElement step = Single(deck);

        Assert.Equal((30, 20, 10, 10), (step.X, step.Y, step.Width, step.Height));
        Assert.Equal(0xFF00FF00, Solid(step.Fill));
        Assert.Equal("Step", Plain(Text(step)));
    }

    [Fact]
    public void ADiagramWithoutItsDrawingIsMarkedForWhatItIs()
    {
        string frame = Frame("http://schemas.openxmlformats.org/drawingml/2006/diagram",
            "<dgm:relIds xmlns:dgm=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\" r:dm=\"rIdMissing\"/>");

        Assert.Equal(new SlideObject(SlideObjectKind.Diagram), Single(PptxBytes.Slide(frame)).Content?.Value);
    }

    [Fact]
    public void APictureIsReadOnceAndCroppedAsTheFileSays()
    {
        string picture = Picture(7, "<a:srcRect l=\"10000\"/>") + Picture(8, string.Empty);
        byte[] deck = PptxBytes.Presentation(
            [new PptxSlide(picture) { Relationships = [("rIdImage", Types + "/image", "../media/image1.png")] }],
            parts: [("ppt/media/image1.png", PngHeader(40, 20))]);

        IReadOnlyList<SlideElement> elements = Elements(deck);

        PictureFill first = Assert.IsType<PictureFill>(elements[0].Fill?.Value);
        PictureFill second = Assert.IsType<PictureFill>(elements[1].Fill?.Value);
        Assert.Equal((ImageEncoding.Png, 40, 20), (first.Image.Encoding, first.Image.PixelWidth, first.Image.PixelHeight));
        Assert.Equal(0.1, first.Crop.Left, 9);
        Assert.Same(first.Image, second.Image);
    }

    [Fact]
    public void APictureKeptOnlyAsSvgIsAPictureNotShownNotAnObject()
    {
        string picture = Picture(7, string.Empty).Replace(
            "<a:blip r:embed=\"rIdImage\"/>",
            "<a:blip><a:extLst><a:ext uri=\"{96DAC541-7B7A-43D3-8B79-37D633B846F1}\"><asvg:svgBlip xmlns:asvg=\"http://schemas.microsoft.com/office/drawing/2016/SVG/main\" r:embed=\"rIdImage\"/></a:ext></a:extLst></a:blip>",
            StringComparison.Ordinal);
        byte[] deck = PptxBytes.Presentation(
            [new PptxSlide(picture) { Relationships = [("rIdImage", Types + "/image", "../media/image1.svg")] }],
            parts: [("ppt/media/image1.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray())]);

        SlideElement element = Single(deck);

        Assert.Null(Assert.IsType<PictureFill>(element.Fill?.Value).Image.Encoding);
        Assert.Null(element.Content);
    }

    private static SlideTable Table(byte[] deck) => Assert.IsType<SlideTable>(Single(deck).Content?.Value);

    private static string Picture(int id, string crop) =>
        $"<p:pic><p:nvPicPr><p:cNvPr id=\"{id}\" name=\"Picture\"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr>" +
        $"<p:blipFill><a:blip r:embed=\"rIdImage\"/>{crop}<a:stretch><a:fillRect/></a:stretch></p:blipFill>" +
        "<p:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"508000\" cy=\"254000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>";

    /// <summary>Two columns of an inch; a header row, a row, and a row whose one cell spans both columns.</summary>
    private static string Grid(string properties, string style = "") =>
        $"<a:tbl><a:tblPr {properties}>{style}</a:tblPr><a:tblGrid><a:gridCol w=\"914400\"/><a:gridCol w=\"914400\"/></a:tblGrid>" +
        $"<a:tr h=\"254000\">{Cell("Name")}{Cell("Value")}</a:tr>" +
        $"<a:tr h=\"254000\">{Cell("a")}{Cell("1")}</a:tr>" +
        "<a:tr h=\"254000\">" + Cell("merged").Replace("<a:tc>", "<a:tc gridSpan=\"2\">", StringComparison.Ordinal) +
        "<a:tc hMerge=\"1\"><a:txBody><a:bodyPr/><a:lstStyle/><a:p/></a:txBody><a:tcPr/></a:tc></a:tr></a:tbl>";

    private static string Cell(string text) =>
        $"<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"en-US\"/><a:t>{text}</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc>";
}
