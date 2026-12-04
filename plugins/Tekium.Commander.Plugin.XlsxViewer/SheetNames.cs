using System.Xml;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// A workbook's own namespaces, transitional and strict, and its relationship types; the package's are in
/// <see cref="Ooxml.PackageNames"/>.
/// </summary>
internal static class SheetNames
{
    internal const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal const string MainStrict = "http://purl.oclc.org/ooxml/spreadsheetml/main";
    internal const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    internal const string DrawingStrict = "http://purl.oclc.org/ooxml/drawingml/main";

    /// <summary>Relationship types of the workbook part end in these.</summary>
    internal const string WorksheetType = "/worksheet";
    internal const string SharedStringsType = "/sharedStrings";
    internal const string ThemeType = "/theme";

    /// <summary>Whether the element is in the workbook namespace, either one.</summary>
    internal static bool IsIn(XmlReader reader) => reader.NamespaceURI is Main or MainStrict;

    /// <summary>Whether the element is the workbook element <paramref name="localName"/>, in either namespace.</summary>
    internal static bool Is(XmlReader reader, string localName) =>
        reader.LocalName == localName && reader.NamespaceURI is Main or MainStrict;
}
