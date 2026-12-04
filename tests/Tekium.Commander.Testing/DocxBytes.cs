using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Tekium.Commander.Testing;

/// <summary>
/// Word documents written by hand: a zip with the parts Word writes, the body given as WordprocessingML. Every
/// namespace a body may use is declared on the document's root, with Word's prefixes.
/// </summary>
public static class DocxBytes
{
    /// <summary>The main part's content type, as Word writes it.</summary>
    public const string WordContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";

    /// <summary>A spreadsheet's main part: an Office package, but not a Word document.</summary>
    public const string SpreadsheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";

    private const string Transitional = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Strict = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    private const string RelationshipTypes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string StrictRelationshipTypes = "http://purl.oclc.org/ooxml/officeDocument/relationships";

    /// <summary>A Word document.</summary>
    /// <param name="body">The children of <c>w:body</c>.</param>
    /// <param name="styles">The children of <c>w:styles</c>, or null for no styles part.</param>
    /// <param name="numbering">The children of <c>w:numbering</c>, or null for no numbering part.</param>
    /// <param name="relationships">The main part's further relationships: id, type's last segment, target, external.</param>
    /// <param name="media">Files under <c>word/</c>, by name relative to it (<c>media/image1.png</c>).</param>
    /// <param name="strict">Written in the strict namespaces (ISO 29500 strict).</param>
    /// <param name="mainContentType">The main part's content type.</param>
    /// <param name="mainPart">Where the main part is.</param>
    public static byte[] Document(
        string body,
        string? styles = null,
        string? numbering = null,
        IReadOnlyList<(string Id, string Type, string Target, bool External)>? relationships = null,
        IReadOnlyList<(string Name, byte[] Content)>? media = null,
        bool strict = false,
        string mainContentType = WordContentType,
        string mainPart = "word/document.xml")
    {
        ArgumentNullException.ThrowIfNull(mainPart);
        string word = strict ? Strict : Transitional;
        string types = strict ? StrictRelationshipTypes : RelationshipTypes;
        string declarations =
            $"xmlns:w=\"{word}\" " +
            $"xmlns:r=\"{(strict ? "http://purl.oclc.org/ooxml/officeDocument/relationships" : "http://schemas.openxmlformats.org/officeDocument/2006/relationships")}\" " +
            "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
            "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
            "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\" " +
            "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" " +
            "xmlns:v=\"urn:schemas-microsoft-com:vml\" " +
            "xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"";

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                $"<Override PartName=\"/{mainPart}\" ContentType=\"{mainContentType}\"/>" +
                "</Types>");
            Add(zip, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                $"<Relationship Id=\"rId1\" Type=\"{types}/officeDocument\" Target=\"{mainPart}\"/>" +
                "</Relationships>");
            Add(zip, mainPart,
                $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document {declarations}><w:body>{body}</w:body></w:document>");

            int slash = mainPart.AsSpan().LastIndexOf('/');
            string folder = mainPart[..(slash + 1)];
            var parts = new StringBuilder();
            if (styles is not null)
            {
                Add(zip, folder + "styles.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:styles {declarations}>{styles}</w:styles>");
                parts.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rIdStyles\" Type=\"{types}/styles\" Target=\"styles.xml\"/>");
            }

            if (numbering is not null)
            {
                Add(zip, folder + "numbering.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:numbering {declarations}>{numbering}</w:numbering>");
                parts.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rIdNumbering\" Type=\"{types}/numbering\" Target=\"numbering.xml\"/>");
            }

            foreach ((string id, string type, string target, bool external) in relationships ?? [])
            {
                parts.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"{id}\" Type=\"{types}/{type}\" Target=\"{target}\"{(external ? " TargetMode=\"External\"" : string.Empty)}/>");
            }

            Add(zip, folder + "_rels/" + mainPart[(slash + 1)..] + ".rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{parts}</Relationships>");

            foreach ((string name, byte[] content) in media ?? [])
            {
                using Stream stream = zip.CreateEntry(folder + name, CompressionLevel.Optimal).Open();
                stream.Write(content);
            }
        }

        return output.ToArray();
    }

    /// <summary>A paragraph of plain runs, one per text.</summary>
    public static string Paragraph(params string[] runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var paragraph = new StringBuilder("<w:p>");
        foreach (string run in runs)
        {
            paragraph.Append("<w:r><w:t xml:space=\"preserve\">").Append(run).Append("</w:t></w:r>");
        }

        return paragraph.Append("</w:p>").ToString();
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        using Stream stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }
}
