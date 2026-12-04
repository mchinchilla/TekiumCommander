using System.Globalization;
using System.Xml;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// A run's formatting as one level of the style hierarchy states it: null where that level says nothing, so levels can
/// be laid over one another (defaults, paragraph style, character style, the run itself).
/// </summary>
internal readonly record struct RunProperties
{
    /// <summary>A character style the run asks for (<c>w:rStyle</c>); only on the run itself.</summary>
    public string? StyleId { get; init; }

    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public bool? Underline { get; init; }

    public bool? Strikethrough { get; init; }

    /// <summary>Raised (+1), lowered (−1) or on the line (0).</summary>
    public int? Position { get; init; }

    /// <summary>The size in points.</summary>
    public double? Size { get; init; }

    /// <summary>0xRRGGBB, or −1 for the default colour (<c>auto</c>).</summary>
    public int? Color { get; init; }

    public bool? Monospace { get; init; }

    /// <summary>Hidden text (<c>w:vanish</c>): Word does not show it unless asked to.</summary>
    public bool? Hidden { get; init; }

    /// <summary><paramref name="over"/> wherever it says something, this elsewhere.</summary>
    public RunProperties With(RunProperties over) => new()
    {
        StyleId = over.StyleId ?? StyleId,
        Bold = over.Bold ?? Bold,
        Italic = over.Italic ?? Italic,
        Underline = over.Underline ?? Underline,
        Strikethrough = over.Strikethrough ?? Strikethrough,
        Position = over.Position ?? Position,
        Size = over.Size ?? Size,
        Color = over.Color ?? Color,
        Monospace = over.Monospace ?? Monospace,
        Hidden = over.Hidden ?? Hidden,
    };

    /// <summary>The style flags the contract carries.</summary>
    public RunStyle Style =>
        (Bold == true ? RunStyle.Bold : RunStyle.None)
        | (Italic == true ? RunStyle.Italic : RunStyle.None)
        | (Underline == true ? RunStyle.Underline : RunStyle.None)
        | (Strikethrough == true ? RunStyle.Strikethrough : RunStyle.None)
        | (Position > 0 ? RunStyle.Superscript : Position < 0 ? RunStyle.Subscript : RunStyle.None)
        | (Monospace == true ? RunStyle.Monospace : RunStyle.None);

    /// <summary>The colour the contract carries: null for the default.</summary>
    public uint? ResolvedColor => Color is >= 0 and int color ? (uint)color : null;

    /// <summary>Reads a <c>w:rPr</c> and consumes it.</summary>
    public static RunProperties Read(XmlReader reader)
    {
        var properties = new RunProperties();
        if (reader.IsEmptyElement)
        {
            return properties;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (!WordReading.IsWord(reader))
            {
                OoxmlReading.Skip(reader);
                continue;
            }

            properties = reader.LocalName switch
            {
                "rStyle" => properties with { StyleId = OoxmlReading.Attribute(reader, "val") },
                "b" => properties with { Bold = OoxmlReading.OnOff(reader) },
                "i" => properties with { Italic = OoxmlReading.OnOff(reader) },
                "u" => properties with { Underline = OoxmlReading.Attribute(reader, "val") is not "none" },
                "strike" or "dstrike" => properties with { Strikethrough = OoxmlReading.OnOff(reader) },
                "vertAlign" => properties with
                {
                    Position = OoxmlReading.Attribute(reader, "val") switch
                    {
                        "superscript" => 1,
                        "subscript" => -1,
                        _ => 0,
                    },
                },
                "sz" => OoxmlReading.Number(reader, "val") is double halfPoints ? properties with { Size = halfPoints / 2 } : properties,
                "color" => ReadColor(reader) is int color ? properties with { Color = color } : properties,
                "rFonts" => properties with { Monospace = IsMonospace(OoxmlReading.Attribute(reader, "ascii") ?? OoxmlReading.Attribute(reader, "hAnsi")) },
                "vanish" => properties with { Hidden = OoxmlReading.OnOff(reader) },
                _ => properties,
            };
            OoxmlReading.Skip(reader);
        }

        return properties;
    }

    private static int? ReadColor(XmlReader reader)
    {
        string? value = OoxmlReading.Attribute(reader, "val");
        if (value is null)
        {
            return null;
        }

        if (value == "auto")
        {
            return -1;
        }

        return value.Length == 6 && int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb) ? rgb : null;
    }

    /// <summary>The faces documents use for code; the app has its own fixed-width face for them.</summary>
    private static bool? IsMonospace(string? font)
    {
        if (font is null)
        {
            return null;
        }

        // "Mono" only as a word of its own: "Roboto Mono" is fixed-width, "Monotype Corsiva" is not.
        return font.Contains("Courier", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Consolas", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Menlo", StringComparison.OrdinalIgnoreCase)
            || font.Equals("Monaco", StringComparison.OrdinalIgnoreCase)
            || font.Contains(" Mono", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Lucida Console", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Source Code", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Cascadia", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Fira Code", StringComparison.OrdinalIgnoreCase);
    }
}
