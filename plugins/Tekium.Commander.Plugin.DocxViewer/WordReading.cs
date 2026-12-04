using System.Xml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>Telling Word's own elements apart, in either of its namespaces.</summary>
internal static class WordReading
{
    /// <summary>Whether the element is in the main Word namespace, transitional or strict.</summary>
    internal static bool IsWord(XmlReader reader) =>
        reader.NamespaceURI is OoxmlNames.Word or OoxmlNames.WordStrict;

    /// <summary>Whether the element is the Word element <paramref name="localName"/>.</summary>
    internal static bool IsWord(XmlReader reader, string localName) => reader.LocalName == localName && IsWord(reader);
}
