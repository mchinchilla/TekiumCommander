using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Tekium.Commander.Testing;

/// <summary>
/// Workbooks written by hand: a zip with the parts a spreadsheet writes, each sheet given as the children of its
/// <c>worksheet</c> element (<c>sheetViews</c>, <c>cols</c>, <c>sheetData</c>, <c>mergeCells</c>, in that order).
/// </summary>
public static class XlsxBytes
{
    /// <summary>The workbook part's content type, as spreadsheets write it.</summary>
    public const string WorkbookContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";

    /// <summary>A binary workbook's main part: under <c>xl/</c>, but not XML.</summary>
    public const string BinaryContentType = "application/vnd.ms-excel.sheet.binary.macroEnabled.main";

    private const string Transitional = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Strict = "http://purl.oclc.org/ooxml/spreadsheetml/main";
    private const string RelationshipTypes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string StrictRelationshipTypes = "http://purl.oclc.org/ooxml/officeDocument/relationships";

    /// <summary>A workbook.</summary>
    /// <param name="sheets">Each sheet: its name, the children of its <c>worksheet</c>, and its state (null, hidden, veryHidden).</param>
    /// <param name="shared">The shared strings, or null for no part.</param>
    /// <param name="styles">The children of <c>styleSheet</c>, or null for no styles part.</param>
    /// <param name="theme">A whole theme part, or null for none.</param>
    /// <param name="workbookProperties">Attributes of <c>workbookPr</c> (<c>date1904="1"</c>).</param>
    /// <param name="strict">Written in the strict namespaces.</param>
    /// <param name="mainContentType">The workbook part's content type.</param>
    /// <param name="chartSheet">Whether a chart sheet comes first, which holds no cells.</param>
    public static byte[] Workbook(
        IReadOnlyList<(string Name, string Content, string? State)> sheets,
        IReadOnlyList<string>? shared = null,
        string? styles = null,
        string? theme = null,
        string workbookProperties = "",
        bool strict = false,
        string mainContentType = WorkbookContentType,
        bool chartSheet = false)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        string main = strict ? Strict : Transitional;
        string types = strict ? StrictRelationshipTypes : RelationshipTypes;
        string r = strict ? "http://purl.oclc.org/ooxml/officeDocument/relationships" : "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        string declarations = $"xmlns=\"{main}\" xmlns:r=\"{r}\"";

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{mainContentType}\"/>" +
                "</Types>");
            Add(zip, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                $"<Relationship Id=\"rId1\" Type=\"{types}/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "</Relationships>");

            var list = new StringBuilder();
            var relationships = new StringBuilder();
            if (chartSheet)
            {
                list.Append("<sheet name=\"Chart\" sheetId=\"99\" r:id=\"rIdChart\"/>");
                relationships.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rIdChart\" Type=\"{types}/chartsheet\" Target=\"chartsheets/sheet1.xml\"/>");
                Add(zip, "xl/chartsheets/sheet1.xml", $"<?xml version=\"1.0\"?><chartsheet {declarations}/>");
            }

            for (int i = 0; i < sheets.Count; i++)
            {
                (string name, string content, string? state) = sheets[i];
                string stateAttribute = state is null ? string.Empty : $" state=\"{state}\"";
                list.Append(CultureInfo.InvariantCulture, $"<sheet name=\"{name}\" sheetId=\"{i + 1}\"{stateAttribute} r:id=\"rIdSheet{i + 1}\"/>");
                relationships.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rIdSheet{i + 1}\" Type=\"{types}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
                Add(zip, $"xl/worksheets/sheet{i + 1}.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet {declarations}>{content}</worksheet>");
            }

            Add(zip, "xl/workbook.xml",
                $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook {declarations}><workbookPr {workbookProperties}/><sheets>{list}</sheets></workbook>");

            if (shared is not null)
            {
                var items = new StringBuilder();
                foreach (string text in shared)
                {
                    items.Append(text.StartsWith('<', StringComparison.Ordinal) ? $"<si>{text}</si>" : $"<si><t xml:space=\"preserve\">{text}</t></si>");
                }

                Add(zip, "xl/sharedStrings.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><sst {declarations} count=\"{shared.Count}\">{items}</sst>");
                relationships.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rIdStrings\" Type=\"{types}/sharedStrings\" Target=\"sharedStrings.xml\"/>");
            }

            if (styles is not null)
            {
                Add(zip, "xl/styles.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><styleSheet {declarations}>{styles}</styleSheet>");
                relationships.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rIdStyles\" Type=\"{types}/styles\" Target=\"styles.xml\"/>");
            }

            if (theme is not null)
            {
                Add(zip, "xl/theme/theme1.xml", theme);
                relationships.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rIdTheme\" Type=\"{types}/theme\" Target=\"theme/theme1.xml\"/>");
            }

            Add(zip, "xl/_rels/workbook.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{relationships}</Relationships>");
        }

        return output.ToArray();
    }

    /// <summary>One sheet named Sheet1 with these children.</summary>
    public static byte[] Sheet(string content, IReadOnlyList<string>? shared = null, string? styles = null) =>
        Workbook([("Sheet1", content, null)], shared, styles);

    /// <summary><c>sheetData</c> with these rows.</summary>
    public static string Data(params string[] rows) => "<sheetData>" + string.Concat(rows) + "</sheetData>";

    private static void Add(ZipArchive zip, string name, string content)
    {
        using Stream stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }
}
