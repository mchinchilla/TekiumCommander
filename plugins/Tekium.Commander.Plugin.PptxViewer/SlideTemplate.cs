using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>A slide master or layout: the placeholders slides inherit from, and its own shapes and background.</summary>
internal sealed class SlideTemplate
{
    private static readonly XNamespace P = DrawingNames.P;

    private readonly List<(PlaceholderKey Key, XElement Element)> _placeholders = [];

    public SlideTemplate(string part, XElement root, SlideTemplate? master)
    {
        Part = part;
        Root = root;
        Master = master;
        Tree = root.Element(P + "cSld")?.Element(P + "spTree");
        foreach (XElement element in Tree?.Elements() ?? [])
        {
            if (PlaceholderKey.Of(element) is { } key)
            {
                _placeholders.Add((key, element));
            }
        }
    }

    public string Part { get; }

    public XElement Root { get; }

    /// <summary>A layout's master; null for a master.</summary>
    public SlideTemplate? Master { get; }

    public XElement? Tree { get; }

    /// <summary>Whether slides on it show the master's shapes (a layout can hide them).</summary>
    public bool ShowsMasterShapes => Emu.Flag(Root, "showMasterSp") ?? true;

    /// <summary>One of a master's text styles (<c>titleStyle</c>, <c>bodyStyle</c>, <c>otherStyle</c>).</summary>
    public XElement? TextStyle(string name) => (Master ?? this).Root.Element(P + "txStyles")?.Element(P + name);

    /// <summary>
    /// A layout's placeholder for a slide's: by index when the slide gives one and the layout has it, by type
    /// otherwise.
    /// </summary>
    public XElement? ForSlide(PlaceholderKey key)
    {
        if (key.Index is long index)
        {
            foreach ((PlaceholderKey candidate, XElement element) in _placeholders)
            {
                if (candidate.Index == index)
                {
                    return element;
                }
            }
        }

        foreach ((PlaceholderKey candidate, XElement element) in _placeholders)
        {
            if (candidate.Type == key.Type)
            {
                return element;
            }
        }

        // A centred title on a layout with only a title, and the like.
        foreach ((PlaceholderKey candidate, XElement element) in _placeholders)
        {
            if (candidate.MasterType == key.MasterType && key.MasterType != "body")
            {
                return element;
            }
        }

        return null;
    }

    /// <summary>A master's placeholder for a layout's or slide's: by its kind.</summary>
    public XElement? ForLayout(PlaceholderKey key)
    {
        foreach ((PlaceholderKey candidate, XElement element) in _placeholders)
        {
            if (candidate.MasterType == key.MasterType)
            {
                return element;
            }
        }

        return null;
    }
}
