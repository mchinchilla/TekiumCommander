namespace Tekium.Commander.Plugin.Ooxml;

/// <summary>
/// The names every Office Open XML package shares, transitional and strict (ISO 29500 has both). Elements are told
/// apart by namespace, never by prefix.
/// </summary>
internal static class PackageNames
{
    internal const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal const string RelationshipsStrict = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    internal const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>Relationship types end in these: the main part, its styles, a picture, a link.</summary>
    internal const string OfficeDocumentType = "/officeDocument";
    internal const string StylesType = "/styles";
    internal const string ImageType = "/image";
    internal const string HyperlinkType = "/hyperlink";
}
