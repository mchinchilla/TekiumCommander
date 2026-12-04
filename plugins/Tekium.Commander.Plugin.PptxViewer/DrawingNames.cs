using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// The XML namespaces and relationship types of a presentation. Parts are loaded with the strict (ISO 29500)
/// namespaces renamed to the transitional ones, so the reader knows only these.
/// </summary>
internal static class DrawingNames
{
    internal static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    internal static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    internal static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>A diagram's drawing, as the program that made it laid it out.</summary>
    internal static readonly XNamespace Dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";

    /// <summary>Strict namespace, and the transitional one it is read as.</summary>
    internal static readonly (XNamespace Strict, XNamespace Transitional)[] StrictNames =
    [
        ("http://purl.oclc.org/ooxml/presentationml/main", P),
        ("http://purl.oclc.org/ooxml/drawingml/main", A),
        ("http://purl.oclc.org/ooxml/officeDocument/relationships", R),
    ];

    internal const string SlideType = "/slide";
    internal const string SlideLayoutType = "/slideLayout";
    internal const string SlideMasterType = "/slideMaster";
    internal const string ThemeType = "/theme";
    internal const string NotesSlideType = "/notesSlide";
    internal const string TableStylesType = "/tableStyles";
    internal const string DiagramDataType = "/diagramData";
}
