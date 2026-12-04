using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>What a placeholder is: its type and its index, by which a slide's placeholder finds its layout's.</summary>
/// <param name="Type">The type as written; <c>obj</c> when the file gives none.</param>
/// <param name="Index">The index; null when the file gives none.</param>
internal readonly record struct PlaceholderKey(string Type, long? Index)
{
    private static readonly XNamespace P = DrawingNames.P;

    /// <summary>The placeholder an element (<c>sp</c>, <c>pic</c>, <c>graphicFrame</c>) is; null for one that is none.</summary>
    public static PlaceholderKey? Of(XElement element)
    {
        XElement? placeholder = null;
        foreach (XElement properties in element.Elements())
        {
            if (properties.Name.LocalName.StartsWith("nv", StringComparison.Ordinal))
            {
                placeholder = properties.Element(P + "nvPr")?.Element(P + "ph");
                break;
            }
        }

        return placeholder is null ? null : new PlaceholderKey(placeholder.Attribute("type")?.Value ?? "obj", Emu.Long(placeholder, "idx"));
    }

    /// <summary>The master's kind for it: a master has only title, body, date, footer, slide number and header.</summary>
    public string MasterType => Type switch
    {
        "title" or "ctrTitle" => "title",
        "dt" or "ftr" or "sldNum" or "hdr" => Type,
        _ => "body",
    };

    /// <summary>Which of the master's text styles its text starts from.</summary>
    public string TextStyle => Type switch
    {
        "title" or "ctrTitle" => "titleStyle",
        "dt" or "ftr" or "sldNum" or "hdr" => "otherStyle",
        _ => "bodyStyle",
    };
}
