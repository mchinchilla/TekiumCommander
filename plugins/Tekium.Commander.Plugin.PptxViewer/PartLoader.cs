using System.Xml;
using System.Xml.Linq;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Loads a presentation's XML parts as trees, each once: slides, layouts and masters are small, and their inheritance
/// needs looking up and down. Strict names are read as transitional; of each <c>mc:AlternateContent</c> only one
/// choice is kept (docs/adr/0040 §3).
/// </summary>
internal sealed class PartLoader(OoxmlPackage package)
{
    /// <summary>A part larger than this is not loaded: a slide, a layout or a master is a few hundred KB at most.</summary>
    internal const long MaxPartBytes = 16L * 1024 * 1024;

    /// <summary>Elements a part may have; past this it is not loaded.</summary>
    internal const int MaxElements = 400_000;

    private static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        MaxCharactersInDocument = MaxPartBytes * 2,
        CloseInput = true,
    };

    private readonly Dictionary<string, XElement?> _loaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, PartRelationship>> _relationships = new(StringComparer.Ordinal);

    public OoxmlPackage Package { get; } = package;

    /// <summary>Whether a part was left out for its size.</summary>
    public bool SkippedLarge { get; private set; }

    /// <summary>A part's root element; null when there is no such part, or it is too large.</summary>
    public XElement? Load(string partName)
    {
        if (_loaded.TryGetValue(partName, out XElement? root))
        {
            return root;
        }

        root = Read(partName);
        _loaded[partName] = root;
        return root;
    }

    /// <summary>A part's relationships, by id.</summary>
    public Dictionary<string, PartRelationship> Relationships(string partName)
    {
        if (!_relationships.TryGetValue(partName, out Dictionary<string, PartRelationship>? relationships))
        {
            relationships = Package.Relationships(partName);
            _relationships[partName] = relationships;
        }

        return relationships;
    }

    /// <summary>The first internal target of a relationship type (<c>/slideLayout</c>) from a part.</summary>
    public string? Target(string partName, string type)
    {
        foreach (PartRelationship relationship in Relationships(partName).Values)
        {
            if (!relationship.External && relationship.Type.EndsWith(type, StringComparison.Ordinal) && Package.Contains(relationship.Target))
            {
                return relationship.Target;
            }
        }

        return null;
    }

    private XElement? Read(string partName)
    {
        if (!Package.Contains(partName))
        {
            return null;
        }

        byte[]? content = Package.ReadBytes(partName, MaxPartBytes);
        if (content is null)
        {
            SkippedLarge = true;
            return null;
        }

        XElement root;
        using (XmlReader reader = XmlReader.Create(new MemoryStream(content), Settings))
        {
            // Whitespace is kept: a run of one space is text.
            root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }

        int count = 0;
        List<XElement>? alternates = null;
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if (++count > MaxElements)
            {
                SkippedLarge = true;
                return null;
            }

            Rename(element);
            if (element.Name == DrawingNames.Mc + "AlternateContent")
            {
                (alternates ??= []).Add(element);
            }
        }

        // Innermost first, so a choice inside a choice is settled before its parent moves it.
        if (alternates is not null)
        {
            for (int i = alternates.Count - 1; i >= 0; i--)
            {
                Settle(alternates[i]);
            }
        }

        return root;
    }

    private static void Rename(XElement element)
    {
        foreach ((XNamespace strict, XNamespace transitional) in DrawingNames.StrictNames)
        {
            if (element.Name.Namespace == strict)
            {
                element.Name = transitional + element.Name.LocalName;
                break;
            }
        }

        if (!element.HasAttributes)
        {
            return;
        }

        List<XAttribute>? renamed = null;
        foreach (XAttribute attribute in element.Attributes())
        {
            foreach ((XNamespace strict, _) in DrawingNames.StrictNames)
            {
                if (attribute.Name.Namespace == strict)
                {
                    (renamed ??= []).Add(attribute);
                    break;
                }
            }
        }

        if (renamed is null)
        {
            return;
        }

        foreach (XAttribute attribute in renamed)
        {
            foreach ((XNamespace strict, XNamespace transitional) in DrawingNames.StrictNames)
            {
                if (attribute.Name.Namespace == strict)
                {
                    attribute.Remove();
                    element.SetAttributeValue(transitional + attribute.Name.LocalName, attribute.Value);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Replaces an alternate with what it offers to readers that know none of the extensions it was written for: its
    /// fallback when it has one, its first choice otherwise.
    /// </summary>
    private static void Settle(XElement alternate)
    {
        XElement? chosen = alternate.Element(DrawingNames.Mc + "Fallback") ?? alternate.Element(DrawingNames.Mc + "Choice");
        if (chosen is null)
        {
            alternate.Remove();
            return;
        }

        alternate.ReplaceWith(chosen.Elements().ToArray());
    }
}
