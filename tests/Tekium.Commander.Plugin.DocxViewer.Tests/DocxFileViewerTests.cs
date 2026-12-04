using System.IO.Compression;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer.Tests;

/// <summary>Recognizing Word documents and reading them into formatted text (docs/adr/0038).</summary>
public sealed class DocxFileViewerTests
{
    private static readonly byte[] Ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0];

    private readonly DocxFileViewer _viewer = new();

    [Fact]
    public void AZipWithWordsPartsIsAWordDocumentWhateverItsName() =>
        Assert.Equal(new Matched(DocxFileViewer.Signature), Match("data.bin", DocxBytes.Document(DocxBytes.Paragraph("Hi"))));

    [Fact]
    public void AZipNamedAsAWordDocumentIsOneLessSurely() =>
        Assert.Equal(new Matched(DocxFileViewer.NamedAndConsistent), Match("report.docx", Zip(("readme.txt", "hello"))));

    [Fact]
    public void AnyOtherZipIsNot() => Assert.Equal(new NoMatch(), Match("photos.zip", Zip(("readme.txt", "hello"))));

    [Fact]
    public void ASpreadsheetIsNot() => Assert.Equal(new NoMatch(), Match("book.xlsx", Zip(("xl/workbook.xml", "<workbook/>"))));

    [Fact]
    public void ACompoundFileIsOneOnlyByItsName()
    {
        Assert.Equal(new Matched(DocxFileViewer.NamedAndConsistent), Match("locked.docx", Ole));
        Assert.Equal(new NoMatch(), Match("old.doc", Ole));
    }

    [Fact]
    public void TheNameAloneDoesNotMakeAWordDocument() => Assert.Equal(new NoMatch(), Match("notes.docx", "hello"u8.ToArray()));

    [Fact]
    public async Task ParagraphsComeInOrderWithTheirText()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(DocxBytes.Paragraph("Hello, ", "world") + DocxBytes.Paragraph() + DocxBytes.Paragraph("Bye")));

        Assert.Equal("DOCX", document.FormatName);
        Assert.Equal(["Hello, world", string.Empty, "Bye"], Texts(document.Blocks));
    }

    [Fact]
    public async Task RunsThatLookAlikeBecomeOne()
    {
        // Word splits text at every edit; the runs here differ only in what does not show.
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:r><w:t>One </w:t></w:r><w:proofErr w:type=\"spellStart\"/><w:r><w:rPr><w:lang w:val=\"es\"/></w:rPr><w:t>two</w:t></w:r>" +
            "<w:r><w:rPr><w:b/></w:rPr><w:t> three</w:t></w:r></w:p>"));

        DocumentParagraph paragraph = Paragraphs(document.Blocks)[0];
        Assert.Equal(2, paragraph.Runs.Count);
        Assert.Equal(new DocumentRun("One two", RunStyle.None, 0, null), paragraph.Runs[0]);
        Assert.Equal(new DocumentRun(" three", RunStyle.Bold, 0, null), paragraph.Runs[1]);
    }

    [Fact]
    public async Task FormattingComesFromDefaultsStylesAndTheRunInThatOrder()
    {
        string styles =
            "<w:docDefaults><w:rPrDefault><w:rPr><w:sz w:val=\"22\"/></w:rPr></w:rPrDefault></w:docDefaults>" +
            "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:rPr><w:color w:val=\"333333\"/></w:rPr></w:style>" +
            "<w:style w:type=\"character\" w:styleId=\"Strong\"><w:name w:val=\"Strong\"/><w:rPr><w:b/><w:i/></w:rPr></w:style>" +
            "<w:style w:type=\"character\" w:styleId=\"Code\"><w:name w:val=\"Code\"/><w:basedOn w:val=\"Strong\"/><w:rPr><w:rFonts w:ascii=\"Consolas\" w:hAnsi=\"Consolas\"/><w:i w:val=\"0\"/></w:rPr></w:style>";
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p>" +
            "<w:r><w:t>plain </w:t></w:r>" +
            "<w:r><w:rPr><w:rStyle w:val=\"Strong\"/></w:rPr><w:t>strong </w:t></w:r>" +
            "<w:r><w:rPr><w:rStyle w:val=\"Code\"/><w:sz w:val=\"18\"/></w:rPr><w:t>code </w:t></w:r>" +
            "<w:r><w:rPr><w:u w:val=\"single\"/><w:strike/><w:vertAlign w:val=\"superscript\"/><w:color w:val=\"auto\"/></w:rPr><w:t>note</w:t></w:r>" +
            "</w:p>",
            styles));

        IReadOnlyList<DocumentRun> runs = Paragraphs(document.Blocks)[0].Runs;
        Assert.Equal(new DocumentRun("plain ", RunStyle.None, 11, 0x333333), runs[0]);
        Assert.Equal(new DocumentRun("strong ", RunStyle.Bold | RunStyle.Italic, 11, 0x333333), runs[1]);
        Assert.Equal(new DocumentRun("code ", RunStyle.Bold | RunStyle.Monospace, 9, 0x333333), runs[2]);
        Assert.Equal(new DocumentRun("note", RunStyle.Underline | RunStyle.Strikethrough | RunStyle.Superscript, 11, null), runs[3]);
    }

    [Fact]
    public async Task HeadingsAreKnownByOutlineLevelOrBuiltInNameNotByTheirTranslatedId()
    {
        // Word in Spanish names the id "Ttulo1"; the built-in name stays "heading 1".
        string styles =
            "<w:style w:type=\"paragraph\" w:styleId=\"Ttulo1\"><w:name w:val=\"heading 1\"/></w:style>" +
            "<w:style w:type=\"paragraph\" w:styleId=\"Capitulo\"><w:name w:val=\"Capítulo\"/><w:pPr><w:outlineLvl w:val=\"1\"/></w:pPr></w:style>" +
            "<w:style w:type=\"paragraph\" w:styleId=\"Sub\"><w:name w:val=\"Sub\"/><w:basedOn w:val=\"Capitulo\"/></w:style>" +
            "<w:style w:type=\"paragraph\" w:styleId=\"Ttulo\"><w:name w:val=\"Title\"/></w:style>";
        RichDocument document = await OpenAsync(DocxBytes.Document(
            Styled("Ttulo", "Title") + Styled("Ttulo1", "One") + Styled("Capitulo", "Two") + Styled("Sub", "Inherited") + DocxBytes.Paragraph("Body") +
            "<w:p><w:pPr><w:outlineLvl w:val=\"2\"/></w:pPr><w:r><w:t>Direct</w:t></w:r></w:p>",
            styles));

        Assert.Equal([1, 1, 2, 2, 0, 3], Paragraphs(document.Blocks).Select(paragraph => paragraph.HeadingLevel));
    }

    [Fact]
    public async Task ListsAreNumberedAsWordCountsThem()
    {
        string numbering =
            "<w:abstractNum w:abstractNumId=\"0\">" +
            "<w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"%1.\"/></w:lvl>" +
            "<w:lvl w:ilvl=\"1\"><w:start w:val=\"1\"/><w:numFmt w:val=\"lowerLetter\"/><w:lvlText w:val=\"%1.%2)\"/></w:lvl>" +
            "<w:lvl w:ilvl=\"2\"><w:start w:val=\"1\"/><w:numFmt w:val=\"upperRoman\"/><w:lvlText w:val=\"%3\"/></w:lvl>" +
            "</w:abstractNum>" +
            "<w:abstractNum w:abstractNumId=\"1\"><w:lvl w:ilvl=\"0\"><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"\"/></w:lvl></w:abstractNum>" +
            "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>" +
            "<w:num w:numId=\"2\"><w:abstractNumId w:val=\"0\"/></w:num>" +
            "<w:num w:numId=\"3\"><w:abstractNumId w:val=\"0\"/><w:lvlOverride w:ilvl=\"0\"><w:startOverride w:val=\"7\"/></w:lvlOverride></w:num>" +
            "<w:num w:numId=\"4\"><w:abstractNumId w:val=\"1\"/></w:num>";
        RichDocument document = await OpenAsync(DocxBytes.Document(
            Listed(1, 0) + Listed(1, 1) + Listed(1, 1) + Listed(1, 2) + Listed(1, 2) + Listed(1, 0) + Listed(1, 1) +
            Listed(2, 0) +   // another list on the same definition counts on
            Listed(3, 0) + Listed(3, 0) +   // one that restarts counts alone
            Listed(4, 0) + DocxBytes.Paragraph("after"),
            numbering: numbering));

        Assert.Equal(
            ["1.", "1.a)", "1.b)", "I", "II", "2.", "2.a)", "3.", "7.", "8.", "•", null],
            Paragraphs(document.Blocks).Select(paragraph => paragraph.ListMarker));
        Assert.Equal([0, 1, 1, 2, 2, 0, 1, 0, 0, 0, 0, 0], Paragraphs(document.Blocks).Select(paragraph => paragraph.ListLevel));
    }

    [Fact]
    public async Task AParagraphStyleCanPutItInAList()
    {
        string styles = "<w:style w:type=\"paragraph\" w:styleId=\"Steps\"><w:name w:val=\"Steps\"/><w:pPr><w:numPr><w:numId w:val=\"1\"/></w:numPr></w:pPr></w:style>";
        string numbering =
            "<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"Step %1:\"/></w:lvl></w:abstractNum>" +
            "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>";

        RichDocument document = await OpenAsync(DocxBytes.Document(Styled("Steps", "Mix") + Styled("Steps", "Bake"), styles, numbering));

        Assert.Equal(["Step 1:", "Step 2:"], Paragraphs(document.Blocks).Select(paragraph => paragraph.ListMarker));
    }

    [Fact]
    public async Task DeletedTextIsLeftOutAndInsertedTextKept()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:r><w:t xml:space=\"preserve\">Keep </w:t></w:r>" +
            "<w:del w:id=\"1\" w:author=\"A\"><w:r><w:delText>gone </w:delText></w:r></w:del>" +
            "<w:ins w:id=\"2\" w:author=\"A\"><w:r><w:t xml:space=\"preserve\">new </w:t></w:r></w:ins>" +
            "<w:moveFrom w:id=\"3\" w:author=\"A\"><w:r><w:t>moved</w:t></w:r></w:moveFrom>" +
            "<w:moveTo w:id=\"4\" w:author=\"A\"><w:r><w:t>moved</w:t></w:r></w:moveTo></w:p>"));

        Assert.Equal(["Keep new moved"], Texts(document.Blocks));
    }

    [Fact]
    public async Task AFieldShowsItsResultNeverItsInstruction()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:r><w:t xml:space=\"preserve\">Page </w:t></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGE \\* MERGEFORMAT </w:instrText></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>3</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>" +
            "<w:r><w:t xml:space=\"preserve\"> of </w:t></w:r>" +
            "<w:fldSimple w:instr=\" NUMPAGES \"><w:r><w:t>9</w:t></w:r></w:fldSimple></w:p>" +
            // A field whose instruction holds a field: only the outer result shows.
            "<w:p><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText>IF </w:instrText></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText>DATE</w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>" +
            "<w:r><w:t>today</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>result</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p>"));

        Assert.Equal(["Page 3 of 9", "result"], Texts(document.Blocks));
    }

    [Fact]
    public async Task OfAlternateContentOnlyTheFirstChoiceIsRead()
    {
        // Word writes a text box twice: as DrawingML and, for older readers, as VML.
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:r><w:t xml:space=\"preserve\">Before </w:t></w:r><w:r><mc:AlternateContent>" +
            "<mc:Choice Requires=\"wps\"><w:drawing><wp:anchor><wp:extent cx=\"914400\" cy=\"457200\"/><a:graphic><a:graphicData>" +
            "<wps:wsp><wps:txbx><w:txbxContent>" + DocxBytes.Paragraph("In the box") + "</w:txbxContent></wps:txbx></wps:wsp>" +
            "</a:graphicData></a:graphic></wp:anchor></w:drawing></mc:Choice>" +
            "<mc:Fallback><w:pict><v:rect><v:textbox><w:txbxContent>" + DocxBytes.Paragraph("In the box") + "</w:txbxContent></v:textbox></v:rect></w:pict></mc:Fallback>" +
            "</mc:AlternateContent></w:r><w:r><w:t>after</w:t></w:r></w:p>" + DocxBytes.Paragraph("Next")));

        // The box is not floated: it follows the paragraph it is anchored in.
        Assert.Equal(["Before after", "In the box", "Next"], Texts(document.Blocks));
    }

    [Fact]
    public async Task ContentControlsSmartTagsAndLinksAreLookedInto()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:sdt><w:sdtPr><w:alias w:val=\"Title\"/></w:sdtPr><w:sdtContent>" + DocxBytes.Paragraph("Controlled") + "</w:sdtContent></w:sdt>" +
            "<w:p><w:smartTag w:uri=\"x\" w:element=\"place\"><w:r><w:t xml:space=\"preserve\">Tegucigalpa, </w:t></w:r></w:smartTag>" +
            "<w:hyperlink r:id=\"rIdLink\"><w:r><w:t>site</w:t></w:r></w:hyperlink>" +
            "<w:hyperlink w:anchor=\"inside\"><w:r><w:t xml:space=\"preserve\"> here</w:t></w:r></w:hyperlink>" +
            "<w:sdt><w:sdtContent><w:r><w:t xml:space=\"preserve\"> inline</w:t></w:r></w:sdtContent></w:sdt></w:p>",
            relationships: [("rIdLink", "hyperlink", "https://example.com/a%20b", true)]));

        Assert.Equal(["Controlled", "Tegucigalpa, site here inline"], Texts(document.Blocks));
        IReadOnlyList<DocumentRun> runs = Paragraphs(document.Blocks)[1].Runs;
        Assert.Equal("site", runs[1].Text);
        Assert.Equal("https://example.com/a%20b", runs[1].Link);
        Assert.Null(runs[2].Link);   // a link inside the document goes nowhere in a reflowed view
    }

    [Fact]
    public async Task TabsAndLineBreaksAreKeptAndPageBreaksAreNot()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:r><w:t>a</w:t><w:tab/><w:t>b</w:t><w:br/><w:t>c</w:t><w:br w:type=\"page\"/><w:t>d</w:t><w:cr/><w:t>e</w:t>" +
            "<w:noBreakHyphen/><w:t>f</w:t></w:r><w:r><w:rPr><w:vanish/></w:rPr><w:t>hidden</w:t></w:r></w:p>"));

        Assert.Equal(["a\tb\ncd\ne‑f"], Texts(document.Blocks));
    }

    [Fact]
    public async Task AlignmentAndDirectionAreKept()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:t>c</w:t></w:r></w:p>" +
            "<w:p><w:pPr><w:jc w:val=\"both\"/></w:pPr><w:r><w:t>j</w:t></w:r></w:p>" +
            "<w:p><w:pPr><w:bidi/><w:jc w:val=\"right\"/></w:pPr><w:r><w:t>שלום</w:t></w:r></w:p>"));

        List<DocumentParagraph> paragraphs = Paragraphs(document.Blocks);
        Assert.Equal([ParagraphAlignment.Center, ParagraphAlignment.Justify, ParagraphAlignment.End], paragraphs.Select(paragraph => paragraph.Alignment));
        Assert.Equal([false, false, true], paragraphs.Select(paragraph => paragraph.RightToLeft));
    }

    [Fact]
    public async Task TablesKeepTheirGridSpansAndNesting()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"4000\"/></w:tblGrid>" +
            "<w:tr><w:tc><w:tcPr><w:gridSpan w:val=\"2\"/></w:tcPr>" + DocxBytes.Paragraph("Header") + "</w:tc></w:tr>" +
            "<w:tr><w:tc>" + DocxBytes.Paragraph("a") + "</w:tc><w:tc>" +
            "<w:tbl><w:tr><w:tc>" + DocxBytes.Paragraph("inner") + "</w:tc></w:tr></w:tbl>" + DocxBytes.Paragraph() +
            "</w:tc></w:tr></w:tbl>"));

        DocumentTable table = Assert.IsType<DocumentTable>(Assert.Single(document.Blocks).Value);
        Assert.Equal([100.0, 200.0], table.ColumnWidths);
        Assert.Equal(2, table.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal(["Header"], Texts(table.Rows[0].Cells[0].Blocks));
        DocumentTable inner = Assert.IsType<DocumentTable>(table.Rows[1].Cells[1].Blocks[0].Value);
        Assert.Equal(["inner"], Texts(inner.Rows[0].Cells[0].Blocks));
    }

    [Fact]
    public async Task ATableIsRuledWhenItOrItsStyleSaysSo()
    {
        string styles =
            "<w:style w:type=\"table\" w:styleId=\"TableGrid\"><w:name w:val=\"Table Grid\"/><w:tblPr><w:tblBorders>" +
            "<w:top w:val=\"single\" w:sz=\"4\"/><w:insideH w:val=\"single\" w:sz=\"4\"/></w:tblBorders></w:tblPr></w:style>" +
            "<w:style w:type=\"table\" w:styleId=\"Mine\"><w:name w:val=\"Mine\"/><w:basedOn w:val=\"TableGrid\"/></w:style>";
        string cell = "<w:tr><w:tc>" + DocxBytes.Paragraph("x") + "</w:tc></w:tr>";
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:tbl>" + cell + "</w:tbl>" +
            "<w:tbl><w:tblPr><w:tblStyle w:val=\"Mine\"/></w:tblPr>" + cell + "</w:tbl>" +
            "<w:tbl><w:tblPr><w:tblStyle w:val=\"Mine\"/><w:tblBorders><w:top w:val=\"nil\"/><w:bottom w:val=\"none\"/></w:tblBorders></w:tblPr>" + cell + "</w:tbl>" +
            "<w:tbl><w:tblPr><w:tblBorders><w:left w:val=\"double\"/></w:tblBorders></w:tblPr>" + cell + "</w:tbl>",
            styles));

        Assert.Equal([false, true, false, true], document.Blocks.Select(block => Assert.IsType<DocumentTable>(block.Value).Borders));
    }

    [Fact]
    public async Task SpacingComesFromTheDocumentAndNeighboursOfAStyleCanShareIt()
    {
        string styles =
            "<w:docDefaults><w:pPrDefault><w:pPr><w:spacing w:after=\"160\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
            "<w:style w:type=\"paragraph\" w:styleId=\"List\"><w:name w:val=\"List Paragraph\"/><w:pPr><w:contextualSpacing/></w:pPr></w:style>";
        RichDocument document = await OpenAsync(DocxBytes.Document(
            DocxBytes.Paragraph("default") +
            "<w:p><w:pPr><w:spacing w:before=\"240\" w:after=\"0\"/></w:pPr><w:r><w:t>own</w:t></w:r></w:p>" +
            Styled("List", "one") + Styled("List", "two") + Styled("List", "three") + DocxBytes.Paragraph("after the list"),
            styles));

        List<DocumentParagraph> paragraphs = Paragraphs(document.Blocks);
        Assert.Equal([null, 12.0, null, 0.0, 0.0, null], paragraphs.Select(paragraph => paragraph.SpaceBefore));
        Assert.Equal([8.0, 0.0, 0.0, 0.0, 8.0, 8.0], paragraphs.Select(paragraph => paragraph.SpaceAfter));
    }

    [Fact]
    public async Task PicturesComeEncodedAtTheirSizeInTheDocument()
    {
        byte[] png = PngHeader(640, 320);
        byte[] emf = [1, 0, 0, 0, 0x6C, 0, 0, 0];
        RichDocument document = await OpenAsync(DocxBytes.Document(
            Drawing("rIdPng", 1270000, 635000) + Drawing("rIdPng", 127000, 127000) + Drawing("rIdEmf", 254000, 254000) +
            "<w:p><w:r><w:pict><v:shape style=\"width:1in;height:36pt\"><v:imagedata r:id=\"rIdPng\"/></v:shape></w:pict></w:r></w:p>",
            relationships: [("rIdPng", "image", "media/image1.png", false), ("rIdEmf", "image", "media/image2.emf", false)],
            media: [("media/image1.png", png), ("media/image2.emf", emf)]));

        DocumentImage[] images = [.. document.Blocks.Select(block => Assert.IsType<DocumentImage>(block.Value))];
        Assert.Equal(4, images.Length);
        Assert.Equal((ImageEncoding?)ImageEncoding.Png, images[0].Encoding);
        Assert.Equal(png, images[0].Content.ToArray());
        Assert.Equal((100.0, 50.0), (images[0].Width, images[0].Height));
        Assert.Equal((640, 320), (images[0].PixelWidth, images[0].PixelHeight));
        Assert.Equal((10.0, 10.0), (images[1].Width, images[1].Height));
        Assert.True(images[0].Content.Span == images[1].Content.Span, "a picture used twice is read once");
        Assert.Null(images[2].Encoding);   // EMF: the app cannot decode it
        Assert.True(images[2].Content.IsEmpty);
        Assert.Equal((72.0, 36.0), (images[3].Width, images[3].Height));
    }

    [Fact]
    public async Task AnEquationIsItsTextInOrder()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:r><w:t xml:space=\"preserve\">So </w:t></w:r><m:oMath><m:r><m:t>E=m</m:t></m:r><m:sSup><m:e><m:r><m:t>c</m:t></m:r></m:e>" +
            "<m:sup><m:r><m:t>2</m:t></m:r></m:sup></m:sSup></m:oMath></w:p>"));

        Assert.Equal(["So E=mc2"], Texts(document.Blocks));
    }

    [Fact]
    public async Task StrictDocumentsAreReadToo()
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            "<w:p><w:r><w:rPr><w:b/></w:rPr><w:t>Strict</w:t></w:r></w:p>", strict: true, mainPart: "word/main.xml"));

        Assert.Equal(new DocumentRun("Strict", RunStyle.Bold, 0, null), Paragraphs(document.Blocks)[0].Runs[0]);
    }

    [Fact]
    public async Task AnEncryptedDocumentSaysSo()
    {
        byte[] encrypted = [.. Ole, .. new byte[600], .. Encoding.Unicode.GetBytes("EncryptedPackage"), .. new byte[100]];

        Assert.Equal(UnreadableReason.Encrypted, Assert.IsType<Unreadable>((await OpenResultAsync(encrypted, "locked.docx")).Value).Reason);
        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>((await OpenResultAsync([.. Ole, .. new byte[700]], "old.docx")).Value).Reason);
    }

    [Fact]
    public async Task ASpreadsheetIsNotReadAsAWordDocument()
    {
        byte[] spreadsheet = DocxBytes.Document(DocxBytes.Paragraph("x"), mainContentType: DocxBytes.SpreadsheetContentType);

        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>((await OpenResultAsync(spreadsheet, "book.docx")).Value).Reason);
    }

    [Theory]
    [InlineData("cut")]
    [InlineData("xml")]
    [InlineData("dtd")]
    public async Task ADamagedDocumentSaysSo(string damage)
    {
        byte[] content = damage switch
        {
            "cut" => DocxBytes.Document(DocxBytes.Paragraph("Hello"))[..200],
            "xml" => DocxBytes.Document("<w:p><w:r><w:t>unclosed</w:r></w:p>"),
            _ => WithDtd(),
        };

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>((await OpenResultAsync(content, "bad.docx")).Value).Reason);
    }

    [Fact]
    public async Task TheFileIsReadThroughAnyHandleAndLetGo()
    {
        var provider = new BytesProvider(randomAccess: false);
        byte[] docx = DocxBytes.Document(DocxBytes.Paragraph("Through a stream"));
        VfsPath path = provider.Add("/inside.docx", docx);

        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe("inside.docx", docx)), CancellationToken.None);

        Assert.Equal(["Through a stream"], Texts(Assert.IsType<RichTextView>(result.Value).Document.Blocks));
        Assert.Equal(docx.Length, Assert.IsType<RichTextView>(result.Value).Document.Length);
        Assert.Equal(1, provider.Opens);
        Assert.Equal(0, provider.OpenHandles);
    }

    [Theory]
    [InlineData("png", 640, 320)]
    [InlineData("gif", 33, 7)]
    [InlineData("bmp", 120, 80)]
    [InlineData("jpeg", 1024, 768)]
    [InlineData("webp-lossy", 300, 200)]
    [InlineData("webp-lossless", 301, 201)]
    [InlineData("webp-extended", 4000, 3000)]
    public void APicturesSizeComesFromItsHeader(string format, int width, int height)
    {
        byte[] content = format switch
        {
            "png" => PngHeader(width, height),
            "gif" => [.. "GIF89a"u8, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8), 0, 0],
            "bmp" => [.. "BM"u8, .. new byte[16], .. BitConverter.GetBytes(width), .. BitConverter.GetBytes(-height), 1, 0, 32, 0],
            // An EXIF segment before the frame: the size is in the start of frame, not at a fixed place.
            "jpeg" => [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x08, 0, 0, 0, 0, 0, 0, 0xFF, 0xC0, 0x00, 0x11, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, .. new byte[12]],
            "webp-lossy" => WebP("VP8 ", [.. new byte[3], 0x9D, 0x01, 0x2A, (byte)width, (byte)(width >> 8), (byte)height, (byte)(height >> 8)]),
            "webp-lossless" => WebP("VP8L", [0x2F, .. BitConverter.GetBytes((uint)(width - 1) | ((uint)(height - 1) << 14))]),
            _ => WebP("VP8X", [0, 0, 0, 0, (byte)(width - 1), (byte)((width - 1) >> 8), (byte)((width - 1) >> 16), (byte)(height - 1), (byte)((height - 1) >> 8), (byte)((height - 1) >> 16)]),
        };

        PictureHeader header = PictureHeader.Read(content);

        Assert.NotNull(header.Encoding);
        Assert.Equal((width, height), (header.Width, header.Height));
    }

    [Fact]
    public void APictureWhoseHeaderMakesNoSenseIsNotShown()
    {
        Assert.Null(PictureHeader.Read(PngHeader(0, 100)).Encoding);
        Assert.Null(PictureHeader.Read([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]).Encoding);
        Assert.Null(PictureHeader.Read([1, 0, 0, 0, 0x6C, 0, 0, 0]).Encoding);   // EMF
    }

    [Fact]
    public async Task NestingWithoutEndIsLeftOutNotFollowed()
    {
        // Each level would be a call: deep enough, the stack runs out and that cannot be caught.
        const int Levels = 50_000;
        string blockLevel = string.Concat(Enumerable.Repeat("<w:sdt><w:sdtContent>", Levels)) + DocxBytes.Paragraph("lost") + string.Concat(Enumerable.Repeat("</w:sdtContent></w:sdt>", Levels));
        string inline = "<w:p><w:r><w:t xml:space=\"preserve\">kept </w:t></w:r>" + string.Concat(Enumerable.Repeat("<w:smartTag>", Levels)) + "<w:r><w:t>lost</w:t></w:r>" + string.Concat(Enumerable.Repeat("</w:smartTag>", Levels)) + "</w:p>";

        RichDocument document = await OpenAsync(DocxBytes.Document(DocxBytes.Paragraph("before") + blockLevel + inline + DocxBytes.Paragraph("after")));

        Assert.Equal(["before", "kept ", "after"], Texts(document.Blocks));
    }

    [Fact]
    public async Task ADocumentOfMoreBlocksThanAViewerShowsIsNotOpened()
    {
        string body = string.Concat(Enumerable.Repeat("<w:p/>", DocumentReader.MaxBlocks + 1));

        Assert.Equal(UnreadableReason.Unsupported, Assert.IsType<Unreadable>((await OpenResultAsync(DocxBytes.Document(body))).Value).Reason);
    }

    [Theory]
    [InlineData("Consolas", true)]
    [InlineData("Courier New", true)]
    [InlineData("Roboto Mono", true)]
    [InlineData("Monotype Corsiva", false)]
    [InlineData("Calibri", false)]
    public async Task FixedWidthFacesAreKnownByName(string font, bool monospace)
    {
        RichDocument document = await OpenAsync(DocxBytes.Document(
            $"<w:p><w:r><w:rPr><w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\"/></w:rPr><w:t>x</w:t></w:r></w:p>"));

        Assert.Equal(monospace, (Paragraphs(document.Blocks)[0].Runs[0].Style & RunStyle.Monospace) != 0);
    }

    [Theory]
    [InlineData("media/image1.png", "word/", "word/media/image1.png")]
    [InlineData("../customXml/item1.xml", "word/", "customXml/item1.xml")]
    [InlineData("/word/media/a%20b.png", "word/", "word/media/a b.png")]
    [InlineData("word/document.xml", "", "word/document.xml")]
    public void TargetsResolveAgainstTheirSource(string target, string folder, string expected) =>
        Assert.Equal(expected, OoxmlPackage.Resolve(folder, target));

    [Theory]
    [InlineData("width:451.3pt;height:300pt", "width", 451.3)]
    [InlineData("position:absolute; height: 2in", "height", 144)]
    [InlineData("width:96px", "width", 72)]
    [InlineData("height:1cm", "width", 0)]
    public void VmlLengthsAreInPoints(string style, string property, double points) =>
        Assert.Equal(points, DocumentReader.StyleLength(style, property), 3);

    private static byte[] PngHeader(int width, int height) =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8,
        (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
        (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
        8, 6, 0, 0, 0,
    ];

    private static byte[] WebP(string chunk, byte[] payload) =>
        [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. Encoding.ASCII.GetBytes(chunk), (byte)payload.Length, 0, 0, 0, .. payload, .. new byte[16]];

    private static string Styled(string styleId, string text) =>
        $"<w:p><w:pPr><w:pStyle w:val=\"{styleId}\"/></w:pPr><w:r><w:t>{text}</w:t></w:r></w:p>";

    private static string Listed(int numberingId, int level) =>
        $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"{numberingId}\"/></w:numPr></w:pPr><w:r><w:t>item</w:t></w:r></w:p>";

    private static string Drawing(string relationshipId, long cx, long cy) =>
        $"<w:p><w:r><w:drawing><wp:inline><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><a:graphic><a:graphicData><pic:pic><pic:blipFill>" +
        $"<a:blip r:embed=\"{relationshipId}\"/></pic:blipFill></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>";

    private static byte[] WithDtd()
    {
        // A document that declares entities: the reader must refuse it, not expand them.
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(new MemoryStream(DocxBytes.Document(DocxBytes.Paragraph("x"))), ZipArchiveMode.Read))
        using (var copy = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                using Stream source = entry.Open();
                using var reader = new StreamReader(source);
                string content = reader.ReadToEnd();
                if (entry.FullName == "word/document.xml")
                {
                    content = content.Replace("<w:document", "<!DOCTYPE w:document [<!ENTITY a \"aaaaaaaaaa\">]><w:document", StringComparison.Ordinal);
                }

                using Stream target = copy.CreateEntry(entry.FullName).Open();
                target.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return output.ToArray();
    }

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string content) in entries)
            {
                using Stream stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return output.ToArray();
    }

    private static List<DocumentParagraph> Paragraphs(IReadOnlyList<DocumentBlock> blocks) =>
        [.. blocks.Select(block => block.Value).OfType<DocumentParagraph>()];

    private static List<string> Texts(IReadOnlyList<DocumentBlock> blocks) =>
        [.. Paragraphs(blocks).Select(paragraph => string.Concat(paragraph.Runs.Select(run => run.Text)))];

    private static ViewerProbe Probe(string name, byte[] data) => new(name, data.Length, data.AsMemory(0, Math.Min(data.Length, ViewerProbe.HeadLength)));

    private ViewerMatch Match(string name, byte[] data) => _viewer.Match(Probe(name, data));

    private async Task<OpenViewResult> OpenResultAsync(byte[] data, string name = "file.docx")
    {
        var provider = new BytesProvider(randomAccess: true);
        VfsPath path = provider.Add("/" + name, data);
        return await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(name, data)), CancellationToken.None);
    }

    private async Task<RichDocument> OpenAsync(byte[] data) => Assert.IsType<RichTextView>((await OpenResultAsync(data)).Value).Document;
}
