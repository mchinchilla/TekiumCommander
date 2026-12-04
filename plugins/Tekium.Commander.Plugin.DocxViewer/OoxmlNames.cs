namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// The namespaces a Word document is written in, transitional and strict (ISO 29500 has both; the strict one is rare
/// but valid). Elements are told apart by these, never by their prefixes.
/// </summary>
internal static class OoxmlNames
{
    internal const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    internal const string WordStrict = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    internal const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal const string RelationshipsStrict = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    internal const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>The main document, styles, numbering, a picture, a link: relationship types end in these.</summary>
    internal const string OfficeDocumentType = "/officeDocument";
    internal const string StylesType = "/styles";
    internal const string NumberingType = "/numbering";
    internal const string ImageType = "/image";
    internal const string HyperlinkType = "/hyperlink";
}
