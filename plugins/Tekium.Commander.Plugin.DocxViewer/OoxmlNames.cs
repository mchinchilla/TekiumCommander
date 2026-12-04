namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// Word's own namespaces, transitional and strict, and its relationship types; the package's are in
/// <see cref="Ooxml.PackageNames"/>.
/// </summary>
internal static class OoxmlNames
{
    internal const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    internal const string WordStrict = "http://purl.oclc.org/ooxml/wordprocessingml/main";

    /// <summary>The numbering part's relationship type ends in this.</summary>
    internal const string NumberingType = "/numbering";
}
