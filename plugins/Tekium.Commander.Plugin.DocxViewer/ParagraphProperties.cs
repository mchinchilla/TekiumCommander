using System.Xml;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>A paragraph's formatting as one level states it: null where it says nothing, as with <see cref="RunProperties"/>.</summary>
internal readonly record struct ParagraphProperties
{
    /// <summary>The paragraph style (<c>w:pStyle</c>); only on the paragraph itself.</summary>
    public string? StyleId { get; init; }

    public ParagraphAlignment? Alignment { get; init; }

    /// <summary>0 to 8 for a heading level, 9 for body text.</summary>
    public int? OutlineLevel { get; init; }

    /// <summary>The list it belongs to; 0 takes it out of one.</summary>
    public int? NumberingId { get; init; }

    public int? ListLevel { get; init; }

    public bool? RightToLeft { get; init; }

    /// <summary>Space above, in points.</summary>
    public double? SpaceBefore { get; init; }

    /// <summary>Space below, in points.</summary>
    public double? SpaceAfter { get; init; }

    /// <summary>No space between it and a neighbour of the same style (<c>w:contextualSpacing</c>): list items, mostly.</summary>
    public bool? ContextualSpacing { get; init; }

    /// <summary><paramref name="over"/> wherever it says something, this elsewhere.</summary>
    public ParagraphProperties With(ParagraphProperties over) => new()
    {
        StyleId = over.StyleId ?? StyleId,
        Alignment = over.Alignment ?? Alignment,
        OutlineLevel = over.OutlineLevel ?? OutlineLevel,
        NumberingId = over.NumberingId ?? NumberingId,
        ListLevel = over.ListLevel ?? ListLevel,
        RightToLeft = over.RightToLeft ?? RightToLeft,
        SpaceBefore = over.SpaceBefore ?? SpaceBefore,
        SpaceAfter = over.SpaceAfter ?? SpaceAfter,
        ContextualSpacing = over.ContextualSpacing ?? ContextualSpacing,
    };

    /// <summary>Reads a <c>w:pPr</c> and consumes it. Its own <c>w:rPr</c> formats the paragraph mark, not the text: skipped.</summary>
    public static ParagraphProperties Read(XmlReader reader)
    {
        var properties = new ParagraphProperties();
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

            switch (reader.LocalName)
            {
                case "pStyle":
                    properties = properties with { StyleId = OoxmlReading.Attribute(reader, "val") };
                    break;
                case "jc":
                    properties = properties with { Alignment = ReadAlignment(OoxmlReading.Attribute(reader, "val")) };
                    break;
                case "outlineLvl":
                    properties = properties with { OutlineLevel = OoxmlReading.Integer(reader, "val") };
                    break;
                case "bidi":
                    properties = properties with { RightToLeft = OoxmlReading.OnOff(reader) };
                    break;
                case "spacing":
                    // In twentieths of a point. "Auto" spacing is the HTML-like spacing Word picks itself: left to the app.
                    properties = properties with
                    {
                        SpaceBefore = OoxmlReading.OnOffAttribute(reader, "beforeAutospacing") ? properties.SpaceBefore : OoxmlReading.Number(reader, "before") / 20,
                        SpaceAfter = OoxmlReading.OnOffAttribute(reader, "afterAutospacing") ? properties.SpaceAfter : OoxmlReading.Number(reader, "after") / 20,
                    };
                    break;
                case "contextualSpacing":
                    properties = properties with { ContextualSpacing = OoxmlReading.OnOff(reader) };
                    break;
                case "numPr":
                    properties = ReadNumbering(reader, properties);
                    continue;   // consumed
            }

            OoxmlReading.Skip(reader);
        }

        return properties;
    }

    private static ParagraphProperties ReadNumbering(XmlReader reader, ParagraphProperties properties)
    {
        if (reader.IsEmptyElement)
        {
            return properties;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "numId"))
            {
                properties = properties with { NumberingId = OoxmlReading.Integer(reader, "val") };
            }
            else if (WordReading.IsWord(reader, "ilvl"))
            {
                properties = properties with { ListLevel = OoxmlReading.Integer(reader, "val") };
            }

            OoxmlReading.Skip(reader);
        }

        return properties;
    }

    private static ParagraphAlignment? ReadAlignment(string? value) => value switch
    {
        "left" or "start" => ParagraphAlignment.Start,
        "center" => ParagraphAlignment.Center,
        "right" or "end" => ParagraphAlignment.End,
        "both" or "distribute" or "lowKashida" or "mediumKashida" or "highKashida" or "thaiDistribute" => ParagraphAlignment.Justify,
        _ => null,
    };
}
