using System.Globalization;
using System.IO.Compression;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.XlsxViewer.Tests;

/// <summary>Recognizing workbooks and reading them into sheets of unformatted cells (docs/adr/0039).</summary>
public sealed class XlsxFileViewerTests
{
    private static readonly byte[] Ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0];

    private readonly XlsxFileViewer _viewer = new();

    [Fact]
    public void AZipWithAWorkbooksPartsIsAWorkbookWhateverItsName() =>
        Assert.Equal(new Matched(OfficeFile.Signature), Match("data.bin", XlsxBytes.Sheet(XlsxBytes.Data())));

    [Fact]
    public void AZipNamedAsAWorkbookIsOneLessSurely() =>
        Assert.Equal(new Matched(OfficeFile.NamedAndConsistent), Match("book.xlsx", Zip(("readme.txt", "hello"))));

    [Fact]
    public void AnyOtherZipIsNot()
    {
        Assert.Equal(new NoMatch(), Match("photos.zip", Zip(("readme.txt", "hello"))));
        Assert.Equal(new NoMatch(), Match("report.docx", Zip(("word/document.xml", "<document/>"))));
    }

    [Fact]
    public void ABinaryWorkbookIsNotThoughItsPartsAreUnderXl() =>
        Assert.Equal(new NoMatch(), Match("book.xlsb", Zip(("xl/workbook.bin", "binary"))));

    [Fact]
    public void ACompoundFileIsOneOnlyByItsName()
    {
        Assert.Equal(new Matched(OfficeFile.NamedAndConsistent), Match("locked.xlsx", Ole));
        Assert.Equal(new NoMatch(), Match("old.xls", Ole));
    }

    [Fact]
    public async Task AnEncryptedWorkbookSaysSoAndALegacyOneIsUnsupported()
    {
        byte[] encrypted = [.. Ole, .. new byte[500], .. Encoding.Unicode.GetBytes("EncryptedPackage"), .. new byte[200]];

        Assert.Equal(UnreadableReason.Encrypted, Unreadable(await OpenResultAsync(encrypted, "locked.xlsx")));
        Assert.Equal(UnreadableReason.Unsupported, Unreadable(await OpenResultAsync([.. Ole, .. new byte[700]], "old.xlsx")));
    }

    [Theory]
    [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")]
    [InlineData(XlsxBytes.BinaryContentType)]
    public async Task APackageWhoseMainPartIsNoWorkbookIsUnsupported(string contentType)
    {
        byte[] other = XlsxBytes.Workbook([("Sheet1", XlsxBytes.Data(), null)], mainContentType: contentType);

        Assert.Equal(UnreadableReason.Unsupported, Unreadable(await OpenResultAsync(other)));
    }

    [Fact]
    public async Task ABrokenPackageOrPartIsDamaged()
    {
        byte[] good = XlsxBytes.Sheet(XlsxBytes.Data("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>"));
        byte[] cut = good[..(good.Length / 2)];
        byte[] badXml = XlsxBytes.Sheet("<sheetData><row><c><v>1</v></row></sheetData>");

        Assert.Equal(UnreadableReason.Damaged, Unreadable(await OpenResultAsync(cut)));
        Assert.Equal(UnreadableReason.Damaged, Unreadable(await OpenResultAsync(badXml)));
    }

    [Fact]
    public async Task EveryKindOfValueComesUnformatted()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Sheet(
            XlsxBytes.Data(
                "<row r=\"1\">" +
                "<c r=\"A1\" t=\"s\"><v>1</v></c>" +
                "<c r=\"B1\"><v>1234.5</v></c>" +
                "<c r=\"C1\" t=\"b\"><v>1</v></c>" +
                "<c r=\"D1\" t=\"e\"><f>1/0</f><v>#DIV/0!</v></c>" +
                "<c r=\"E1\" t=\"str\"><f>A1&amp;\"!\"</f><v>second!</v></c>" +
                "<c r=\"F1\" t=\"inlineStr\"><is><t>inline</t></is></c>" +
                "<c r=\"G1\" t=\"d\"><v>2024-01-01T12:00:00</v></c>" +
                "<c r=\"H1\" s=\"1\"/>" +
                "<c r=\"I1\"/>" +
                "<c r=\"J1\"><f>SUM(B1)</f></c>" +
                "</row>"),
            shared: ["first", "second"],
            styles: "<cellXfs count=\"2\"><xf numFmtId=\"0\"/><xf numFmtId=\"0\" fillId=\"0\"/></cellXfs>"));

        Worksheet sheet = Assert.Single(workbook.Sheets);
        SheetCell[] cells = sheet.Cells.ToArray();
        Assert.Equal(
            [(0, CellKind.Text), (1, CellKind.Number), (2, CellKind.Boolean), (3, CellKind.Error), (4, CellKind.Text), (5, CellKind.Text), (6, CellKind.Number), (7, CellKind.Blank)],
            cells.Select(cell => (cell.Column, cell.Kind)));
        Assert.Equal("second", workbook.Strings[(int)cells[0].Value]);
        Assert.Equal(1234.5, cells[1].Value);
        Assert.Equal(1, cells[2].Value);
        Assert.Equal("#DIV/0!", workbook.Strings[(int)cells[3].Value]);
        Assert.Equal("second!", workbook.Strings[(int)cells[4].Value]);
        Assert.Equal("inline", workbook.Strings[(int)cells[5].Value]);
        Assert.Equal(45292.5, cells[6].Value);
        Assert.Equal((1, 8), (sheet.RowCount, sheet.ColumnCount));
    }

    [Fact]
    public async Task EmptyTextIsAValueThatStopsTextBeforeIt()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Sheet(
            XlsxBytes.Data(
                "<row r=\"1\">" +
                "<c r=\"A1\" t=\"s\"><v>0</v></c>" +
                "<c r=\"B1\" t=\"str\"><f>\"\"</f><v></v></c>" +
                "<c r=\"C1\" t=\"inlineStr\"><is><t></t></is></c>" +
                "<c r=\"D1\" t=\"s\" s=\"1\"><v>0</v></c>" +
                "</row>"),
            shared: [""],
            styles: "<cellXfs count=\"2\"><xf numFmtId=\"0\"/><xf numFmtId=\"0\" fillId=\"0\"/></cellXfs>"));

        // A formula giving "" is how a spreadsheet user stops text running over: it must not read as an empty cell.
        SheetCell[] cells = Assert.Single(workbook.Sheets).Cells.ToArray();
        Assert.Equal([(0, CellKind.Text), (1, CellKind.Text), (2, CellKind.Text), (3, CellKind.Text)], cells.Select(cell => (cell.Column, cell.Kind)));
        Assert.All(cells, cell => Assert.Equal(string.Empty, workbook.Strings[(int)cell.Value]));
    }

    [Fact]
    public async Task SharedStringsJoinTheirRunsAndLeaveOutReadingAids()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Sheet(
            XlsxBytes.Data("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"s\"><v>9</v></c></row>"),
            shared:
            [
                "<r><rPr><b/></rPr><t>Bold</t></r><r><t xml:space=\"preserve\"> and plain</t></r>",
                "<t>東京</t><rPh sb=\"0\" eb=\"2\"><t>トウキョウ</t></rPh>",
            ]));

        SheetCell[] cells = workbook.Sheets[0].Cells.ToArray();
        Assert.Equal(["Bold and plain", "東京"], cells.Select(cell => workbook.Strings[(int)cell.Value]));   // index 9 is not a string: left out
    }

    [Fact]
    public async Task CharactersXmlCannotHoldAreUnescaped()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Sheet(
            XlsxBytes.Data("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c></row>"),
            shared: ["one_x000D_\ntwo _x005F_x0041_"]));

        Assert.Equal("one\r\ntwo _x0041_", workbook.Strings[0]);
    }

    [Fact]
    public async Task RowsAndCellsWithoutAddressesFollowTheOneBefore()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Sheet(XlsxBytes.Data(
            "<row><c><v>1</v></c><c><v>2</v></c></row>",
            "<row r=\"5\"><c r=\"C5\"><v>3</v></c><c><v>4</v></c></row>",
            "<row><c><v>5</v></c></row>")));

        Assert.Equal([(0, 0), (0, 1), (4, 2), (4, 3), (5, 0)], workbook.Sheets[0].Cells.ToArray().Select(cell => (cell.Row, cell.Column)));
    }

    [Fact]
    public async Task CellsWrittenOutOfOrderComeSorted()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Sheet(XlsxBytes.Data(
            "<row r=\"3\"><c r=\"B3\"><v>1</v></c><c r=\"A3\"><v>2</v></c></row>",
            "<row r=\"1\"><c r=\"A1\"><v>3</v></c></row>")));

        Assert.Equal([(0, 0), (2, 0), (2, 1)], workbook.Sheets[0].Cells.ToArray().Select(cell => (cell.Row, cell.Column)));
    }

    [Fact]
    public async Task StylesComeResolved()
    {
        string styles =
            "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.000\"/></numFmts>" +
            "<fonts count=\"3\">" +
            "<font><sz val=\"11\"/><name val=\"Calibri\"/></font>" +
            "<font><b/><i/><u/><sz val=\"14\"/><color rgb=\"FFC00000\"/><name val=\"Arial\"/></font>" +
            "<font><strike/><vertAlign val=\"superscript\"/><color theme=\"1\"/><name val=\"Courier New\"/></font>" +
            "</fonts>" +
            "<fills count=\"4\">" +
            "<fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor theme=\"4\" tint=\"0.5\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor indexed=\"10\"/></patternFill></fill>" +
            "</fills>" +
            "<borders count=\"2\"><border/><border><left style=\"thin\"/><right/><top style=\"none\"/><bottom style=\"double\"/></border></borders>" +
            "<cellXfs count=\"4\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/>" +
            "<xf numFmtId=\"164\" fontId=\"1\" fillId=\"2\" borderId=\"1\" applyAlignment=\"1\"><alignment horizontal=\"right\" vertical=\"center\" wrapText=\"1\" indent=\"2\"/></xf>" +
            "<xf numFmtId=\"10\" fontId=\"2\" fillId=\"3\"><alignment horizontal=\"centerContinuous\" vertical=\"top\"/></xf>" +
            "<xf numFmtId=\"999\" fontId=\"7\" fillId=\"9\" borderId=\"9\"/>" +
            "</cellXfs>";

        IReadOnlyList<CellStyle> parsed = (await OpenAsync(XlsxBytes.Sheet(XlsxBytes.Data(), styles: styles))).Styles;

        Assert.Equal(new CellStyle("General") { FontSize = 11 }, parsed[0]);
        Assert.Equal(new CellStyle("#,##0.000")
        {
            Font = RunStyle.Bold | RunStyle.Italic | RunStyle.Underline,
            FontSize = 14,
            Color = 0xFFC00000,
            Fill = 0xFFA2B8E2,   // the default theme's accent 1, half way to white
            Horizontal = CellAlignment.End,
            Vertical = CellVerticalAlignment.Center,
            Wrap = true,
            Indent = 2,
            Borders = CellBorders.Start | CellBorders.Bottom,
        }, parsed[1]);
        Assert.Equal(new CellStyle("0.00%")
        {
            Font = RunStyle.Strikethrough | RunStyle.Superscript | RunStyle.Monospace,
            Color = 0xFF000000,   // theme 1 is dark 1: the theme part lists dark before light, cells count light first
            Fill = 0xFFFF0000,
            Horizontal = CellAlignment.Center,
            Vertical = CellVerticalAlignment.Top,
        }, parsed[2]);
        Assert.Equal(new CellStyle("General"), parsed[3]);   // indexes past the lists take the defaults
    }

    [Fact]
    public async Task TheThemesColoursAreTheWorkbooks()
    {
        const string Theme =
            "<?xml version=\"1.0\"?><a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:themeElements><a:clrScheme name=\"x\">" +
            "<a:dk1><a:sysClr val=\"windowText\" lastClr=\"111111\"/></a:dk1><a:lt1><a:srgbClr val=\"EEEEEE\"/></a:lt1>" +
            "<a:dk2><a:srgbClr val=\"222222\"/></a:dk2><a:lt2><a:srgbClr val=\"DDDDDD\"/></a:lt2>" +
            "<a:accent1><a:srgbClr val=\"123456\"/></a:accent1>" +
            "</a:clrScheme></a:themeElements></a:theme>";
        string styles = "<fonts><font><color theme=\"0\"/></font><font><color theme=\"4\"/></font></fonts><cellXfs><xf fontId=\"0\"/><xf fontId=\"1\"/></cellXfs>";

        Workbook workbook = await OpenAsync(XlsxBytes.Workbook([("Sheet1", XlsxBytes.Data(), null)], styles: styles, theme: Theme));

        Assert.Equal([0xFFEEEEEE, 0xFF123456], workbook.Styles.Select(style => style.Color!.Value));
    }

    [Theory]
    [InlineData(14, "en-US", "m/d/yyyy")]
    [InlineData(14, "es-ES", "{short}")]
    [InlineData(22, "es-ES", "{short} h:mm")]
    [InlineData(4, "es-ES", "#,##0.00")]
    [InlineData(49, "en-US", "@")]
    [InlineData(150, "en-US", "General")]
    public void BuiltInFormatsAreWrittenOut(int id, string culture, string code)
    {
        byte[] book = XlsxBytes.Sheet(XlsxBytes.Data(), styles: $"<cellXfs><xf numFmtId=\"{id}\"/></cellXfs>");

        OpenViewResult result = XlsxFileViewer.Parse(VfsPath.Local("/b.xlsx"), book, book.Length, CultureInfo.GetCultureInfo(culture), CancellationToken.None);

        // The short date is the culture's, which the platform's data decides (d/M/yyyy or dd/MM/yyyy for Spain).
        ArgumentNullException.ThrowIfNull(code);
        code = code.Replace("{short}", CultureInfo.GetCultureInfo(culture).DateTimeFormat.ShortDatePattern.Replace('M', 'm'), StringComparison.Ordinal);
        Assert.Equal(code, Assert.IsType<SheetView>(result.Value).Workbook.Styles[0].NumberFormat.Replace("\\", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSheetsViewAndSizesComeAlong()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Sheet(
            "<sheetViews><sheetView rightToLeft=\"1\" showGridLines=\"0\" workbookViewId=\"0\"><pane xSplit=\"1\" ySplit=\"2\" topLeftCell=\"B3\" state=\"frozen\"/></sheetView></sheetViews>" +
            "<sheetFormatPr defaultRowHeight=\"20\"/>" +
            "<cols><col min=\"2\" max=\"3\" width=\"20.7109375\" customWidth=\"1\"/><col min=\"5\" max=\"5\" width=\"9\" hidden=\"1\"/></cols>" +
            XlsxBytes.Data("<row r=\"1\" ht=\"30\" customHeight=\"1\"><c r=\"A1\"><v>1</v></c></row>", "<row r=\"2\" hidden=\"1\"><c r=\"A2\"><v>2</v></c></row>", "<row r=\"3\" ht=\"20\"><c r=\"A3\"><v>3</v></c></row>") +
            "<mergeCells count=\"1\"><mergeCell ref=\"B5:D7\"/></mergeCells>"));

        Worksheet sheet = workbook.Sheets[0];
        Assert.True(sheet.RightToLeft);
        Assert.False(sheet.ShowGridLines);
        Assert.Equal((2, 1), (sheet.FrozenRows, sheet.FrozenColumns));
        Assert.Equal(20, sheet.DefaultRowHeight);
        Assert.Equal([new SheetColumns(1, 2, 108.75, false), new SheetColumns(4, 4, 47.25, true)], sheet.Columns);
        Assert.Equal([new SheetRow(0, 30, false), new SheetRow(1, 20, true)], sheet.Rows);   // row 3 is the default height
        Assert.Equal([new CellRange(4, 1, 6, 3)], sheet.Merged);
        Assert.Equal((7, 4), (sheet.RowCount, sheet.ColumnCount));   // the merged range reaches past the cells
    }

    [Theory]
    [InlineData(8.43, 44.25)]   // what Excel shows as 8.43 is stored as 9.140625; 8.43 alone is 59 pixels
    [InlineData(9.140625, 48)]
    [InlineData(0, 0)]
    public void ColumnWidthsAreTheSpreadsheetsPixels(double characters, double points) =>
        Assert.Equal(points, WorksheetReader.ColumnPoints(characters), 2);

    [Fact]
    public async Task SheetsComeInOrderWithTheirStateAndChartSheetsAreLeftOut()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Workbook(
            [("Visible", XlsxBytes.Data(), null), ("Secret", XlsxBytes.Data(), "veryHidden"), ("Later", XlsxBytes.Data(), "hidden")],
            workbookProperties: "date1904=\"1\"",
            chartSheet: true));

        Assert.Equal([("Visible", false), ("Secret", true), ("Later", true)], workbook.Sheets.Select(sheet => (sheet.Name, sheet.Hidden)));
        Assert.True(workbook.Date1904);
    }

    [Fact]
    public async Task AStrictWorkbookIsReadTheSame()
    {
        Workbook workbook = await OpenAsync(XlsxBytes.Workbook(
            [("Strict", XlsxBytes.Data("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c></row>"), null)],
            shared: ["strict text"],
            strict: true));

        Assert.Equal("strict text", workbook.Strings[(int)workbook.Sheets[0].Cells.Span[0].Value]);
    }

    [Fact]
    public async Task AWorkbookOfOnlyChartsIsUnsupported() =>
        Assert.Equal(UnreadableReason.Unsupported, Unreadable(await OpenResultAsync(XlsxBytes.Workbook([], chartSheet: true))));

    [Fact]
    public void PastTheCellBudgetASheetStopsAfterAWholeRowAndSaysSo()
    {
        var rows = new StringBuilder();
        for (int row = 1; row <= 10; row++)
        {
            rows.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\"><c r=\"A{row}\"><v>{row}</v></c><c r=\"B{row}\"><v>{row}</v></c><c r=\"C{row}\"><v>{row}</v></c></row>");
        }

        byte[] book = XlsxBytes.Workbook([("One", XlsxBytes.Data(rows.ToString()), null), ("Two", XlsxBytes.Data(rows.ToString()), null)]);

        Workbook workbook = Assert.IsType<SheetView>(XlsxFileViewer.Parse(VfsPath.Local("/b.xlsx"), book, book.Length, CultureInfo.InvariantCulture, CancellationToken.None, maxCells: 10).Value).Workbook;

        Assert.Equal((12, true), (workbook.Sheets[0].Cells.Length, workbook.Sheets[0].Truncated));   // four whole rows
        Assert.Equal((4, 3), (workbook.Sheets[0].RowCount, workbook.Sheets[0].ColumnCount));
        Assert.Equal((0, true), (workbook.Sheets[1].Cells.Length, workbook.Sheets[1].Truncated));
    }

    [Fact]
    public void ACancelledOpenStopsReading()
    {
        var rows = new StringBuilder();
        for (int row = 1; row <= 10_000; row++)
        {
            rows.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\"><c r=\"A{row}\"><v>{row}</v></c></row>");
        }

        byte[] book = XlsxBytes.Sheet(XlsxBytes.Data(rows.ToString()));

        Assert.IsType<Cancelled>(XlsxFileViewer.Parse(VfsPath.Local("/b.xlsx"), book, book.Length, CultureInfo.InvariantCulture, new CancellationToken(canceled: true)).Value);
    }

    [Fact]
    public async Task AWorkbookIsReadThroughTheProviderWhole()
    {
        byte[] book = XlsxBytes.Sheet(XlsxBytes.Data("<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Through a stream</t></is></c></row>"));
        var provider = new BytesProvider(randomAccess: false);
        VfsPath path = provider.Add("/inside.xlsx", book);

        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe("inside.xlsx", book)), CancellationToken.None);

        Workbook workbook = Assert.IsType<SheetView>(result.Value).Workbook;
        Assert.Equal(["Through a stream"], workbook.Strings);
        Assert.Equal(book.Length, workbook.Length);
        Assert.Equal("XLSX", workbook.FormatName);
    }

    [Theory]
    [InlineData("A1", 0, 0)]
    [InlineData("$AB$12", 11, 27)]
    [InlineData("XFD1048576", 1_048_575, 16_383)]
    public void AddressesCountFromZero(string address, int row, int column) =>
        Assert.Equal((row, column), CellReference.Parse(address));

    [Theory]
    [InlineData("XFE1")]
    [InlineData("A0")]
    [InlineData("A1048577")]
    [InlineData("1A")]
    [InlineData("")]
    public void AnAddressOutsideASheetIsNone(string address) => Assert.Null(CellReference.Parse(address));

    private static UnreadableReason Unreadable(OpenViewResult result) => Assert.IsType<Unreadable>(result.Value).Reason;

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

    private static ViewerProbe Probe(string name, byte[] data) => new(name, data.Length, data.AsMemory(0, Math.Min(data.Length, ViewerProbe.HeadLength)));

    private ViewerMatch Match(string name, byte[] data) => _viewer.Match(Probe(name, data));

    private async Task<OpenViewResult> OpenResultAsync(byte[] data, string name = "file.xlsx")
    {
        var provider = new BytesProvider(randomAccess: true);
        VfsPath path = provider.Add("/" + name, data);
        return await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(name, data)), CancellationToken.None);
    }

    private async Task<Workbook> OpenAsync(byte[] data) => Assert.IsType<SheetView>((await OpenResultAsync(data)).Value).Workbook;
}
