using System.Globalization;
using System.Xml;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// Reads the main document's body into blocks (docs/adr/0038 §3). One pass over the part, in order: lists are counted
/// and fields resolved as they come.
/// </summary>
/// <remarks>
/// What gives wrong text when missed: deleted revisions are skipped and inserted ones kept; content controls, smart tags
/// and links are looked into; of an <c>mc:AlternateContent</c> only the first choice is read, or a text box would show
/// twice; of a field only its result, never its instruction.
/// </remarks>
internal sealed class DocumentReader(OoxmlPackage package, WordStyles styles, WordNumbering numbering, Dictionary<string, PartRelationship> relationships)
{
    /// <summary>A picture past this is shown as a placeholder.</summary>
    internal const long MaxPictureBytes = 32L * 1024 * 1024;

    /// <summary>Pictures kept in all; past this the rest are placeholders.</summary>
    internal const long MaxPicturesBytes = 128L * 1024 * 1024;

    /// <summary>Tables nested deeper than this are left out.</summary>
    internal const int MaxTableDepth = 8;

    /// <summary>
    /// Elements nested deeper than this are left out: content controls and revisions can nest without end, and each
    /// level is a call. Real documents stay within a few dozen.
    /// </summary>
    internal const int MaxDepth = 256;

    /// <summary>Past this many blocks the document is not shown: tens of millions of empty paragraphs fit in a part.</summary>
    internal const int MaxBlocks = 1_000_000;

    private const double PointsPerEmu = 1.0 / 12700;
    private const double PointsPerTwip = 1.0 / 20;

    private readonly Dictionary<string, (PictureHeader Header, ReadOnlyMemory<byte> Content)> _pictures = new(StringComparer.Ordinal);

    /// <summary>One entry per complex field open now: whether it is past its separator, showing its result.</summary>
    private readonly List<bool> _fields = [];
    private long _pictureBytes;
    private int _blocks;

    /// <summary>The last paragraph added, where it went and its style: for spacing between neighbours of a style.</summary>
    private (List<DocumentBlock> Into, int Index, string? StyleId, bool Contextual)? _last;

    /// <summary>Whether the body held more than <see cref="MaxBlocks"/> blocks; what was read is then cut short.</summary>
    public bool TooLarge { get; private set; }

    /// <summary>Reads the part to its end and returns its body.</summary>
    public List<DocumentBlock> Read(XmlReader reader)
    {
        var blocks = new List<DocumentBlock>();
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && WordReading.IsWord(reader, "body"))
            {
                BlockChildren(reader, blocks, 0);
            }
        }

        return blocks;
    }

    private static bool IsAlternateContent(XmlReader reader) =>
        reader.LocalName == "AlternateContent" && reader.NamespaceURI == PackageNames.MarkupCompatibility;

    /// <summary>
    /// Moves into the first <c>mc:Choice</c> of the <c>mc:AlternateContent</c> the reader is on; false when it has none.
    /// The caller reads the choice's children, then calls <see cref="LeaveAlternate"/>.
    /// </summary>
    private static bool EnterChoice(XmlReader reader, out int alternateDepth)
    {
        alternateDepth = reader.Depth;
        if (reader.IsEmptyElement)
        {
            return false;
        }

        while (OoxmlReading.NextChild(reader, alternateDepth))
        {
            if (reader.LocalName == "Choice" && reader.NamespaceURI == PackageNames.MarkupCompatibility)
            {
                return true;
            }

            OoxmlReading.Skip(reader);
        }

        return false;
    }

    /// <summary>Skips what is left of the alternate content after its choice (the fallbacks).</summary>
    private static void LeaveAlternate(XmlReader reader, int alternateDepth)
    {
        while (reader.Depth > alternateDepth && reader.Read())
        {
        }
    }

    private void BlockChildren(XmlReader reader, List<DocumentBlock> into, int tableDepth)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            Block(reader, into, tableDepth);
        }
    }

    /// <summary>Whether the element the reader is on is skipped whole: too deep, or the document is already too large.</summary>
    private bool LeftOut(XmlReader reader)
    {
        if (reader.Depth <= MaxDepth && !TooLarge)
        {
            return false;
        }

        OoxmlReading.Skip(reader);   // iterative: no call per level
        return true;
    }

    private void Counted()
    {
        if (++_blocks > MaxBlocks)
        {
            TooLarge = true;
        }
    }

    /// <summary>One element where paragraphs and tables go: the body, a cell, a text box.</summary>
    private void Block(XmlReader reader, List<DocumentBlock> into, int tableDepth)
    {
        if (LeftOut(reader))
        {
            return;
        }

        if (IsAlternateContent(reader))
        {
            if (EnterChoice(reader, out int alternateDepth))
            {
                BlockChildren(reader, into, tableDepth);
            }

            LeaveAlternate(reader, alternateDepth);
            return;
        }

        if (!WordReading.IsWord(reader))
        {
            OoxmlReading.Skip(reader);
            return;
        }

        switch (reader.LocalName)
        {
            case "p":
                Paragraph(reader, into, tableDepth);
                break;
            case "tbl":
                Table(reader, into, tableDepth);
                break;
            case "sdt" or "sdtContent" or "customXml" or "ins" or "moveTo":
                BlockChildren(reader, into, tableDepth);
                break;
            default:
                OoxmlReading.Skip(reader);   // sectPr, del, bookmarks, and what this viewer does not show
                break;
        }
    }

    private void Paragraph(XmlReader reader, List<DocumentBlock> into, int tableDepth)
    {
        string? defaultStyle = styles.DefaultParagraphStyle;
        var builder = new ParagraphBuilder(styles.DefaultRun.With(styles.Resolve(defaultStyle).Run));
        ParagraphProperties direct = default;
        if (!reader.IsEmptyElement)
        {
            int depth = reader.Depth;
            while (OoxmlReading.NextChild(reader, depth))
            {
                if (WordReading.IsWord(reader, "pPr"))
                {
                    // Always the first child: the runs after it start from its style.
                    direct = ParagraphProperties.Read(reader);
                    builder.BaseRun = styles.DefaultRun.With(styles.Resolve(direct.StyleId ?? defaultStyle).Run);
                }
                else
                {
                    Inline(reader, builder, null, tableDepth);
                }
            }
        }

        string? styleId = direct.StyleId ?? defaultStyle;
        ParagraphProperties style = styles.Resolve(styleId).Paragraph;
        ParagraphProperties effective = styles.DefaultParagraph.With(style).With(direct);
        int headingLevel = direct.OutlineLevel is >= 0 and < 9 and int outline ? Math.Min(outline + 1, 6) : styles.HeadingLevel(styleId);
        int listLevel = effective.ListLevel ?? 0;
        string? marker = effective.NumberingId is > 0 and int numberingId ? numbering.Next(numberingId, listLevel) : null;

        List<DocumentRun> runs = builder.Finish();
        if (runs.Count > 0 || builder.Anchored.Count == 0 || marker is not null)
        {
            bool contextual = effective.ContextualSpacing == true;
            var paragraph = new DocumentParagraph(runs, effective.Alignment ?? ParagraphAlignment.Start)
            {
                HeadingLevel = headingLevel,
                ListMarker = marker,
                ListLevel = marker is null ? 0 : Math.Clamp(listLevel, 0, 8),
                RightToLeft = effective.RightToLeft ?? false,
                SpaceBefore = effective.SpaceBefore,
                SpaceAfter = effective.SpaceAfter,
            };

            // Contextual spacing: no space between this and a neighbour of the same style, on the side of whichever asks.
            if (_last is { } last && ReferenceEquals(last.Into, into) && last.Index == into.Count - 1 && last.StyleId == styleId
                && into[last.Index].Value is DocumentParagraph previous)
            {
                if (contextual)
                {
                    paragraph = paragraph with { SpaceBefore = 0 };
                }

                if (last.Contextual)
                {
                    into[last.Index] = previous with { SpaceAfter = 0 };
                }
            }

            into.Add(paragraph);
            Counted();
            _last = (into, into.Count - 1, styleId, contextual);
        }

        into.AddRange(builder.Anchored);
    }

    private void InlineChildren(XmlReader reader, ParagraphBuilder builder, string? link, int tableDepth)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            Inline(reader, builder, link, tableDepth);
        }
    }

    /// <summary>One element inside a paragraph.</summary>
    private void Inline(XmlReader reader, ParagraphBuilder builder, string? link, int tableDepth)
    {
        if (LeftOut(reader))
        {
            return;
        }

        if (IsAlternateContent(reader))
        {
            if (EnterChoice(reader, out int alternateDepth))
            {
                InlineChildren(reader, builder, link, tableDepth);
            }

            LeaveAlternate(reader, alternateDepth);
            return;
        }

        if (reader.LocalName is "oMath" or "oMathPara")
        {
            Equation(reader, builder, link);
            return;
        }

        if (!WordReading.IsWord(reader))
        {
            OoxmlReading.Skip(reader);
            return;
        }

        switch (reader.LocalName)
        {
            case "r":
                Run(reader, builder, link, tableDepth);
                break;
            case "hyperlink":
                InlineChildren(reader, builder, ExternalLink(OoxmlReading.RelationshipAttribute(reader, "id")) ?? link, tableDepth);
                break;
            case "sdt" or "sdtContent" or "smartTag" or "ins" or "moveTo" or "customXml" or "fldSimple" or "dir" or "bdo":
                InlineChildren(reader, builder, link, tableDepth);
                break;
            default:
                OoxmlReading.Skip(reader);   // del, moveFrom, bookmarks, proofing marks, comments
                break;
        }
    }

    private void Run(XmlReader reader, ParagraphBuilder builder, string? link, int tableDepth)
    {
        RunProperties properties = builder.BaseRun;
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "rPr"))
            {
                // Always the first child: the character style, then the run's own formatting.
                RunProperties direct = RunProperties.Read(reader);
                properties = builder.BaseRun.With(styles.Resolve(direct.StyleId).Run).With(direct);
            }
            else
            {
                RunContent(reader, builder, properties, link, tableDepth);
            }
        }
    }

    /// <summary>One element inside a run.</summary>
    private void RunContent(XmlReader reader, ParagraphBuilder builder, RunProperties properties, string? link, int tableDepth)
    {
        if (LeftOut(reader))
        {
            return;
        }

        if (IsAlternateContent(reader))
        {
            if (EnterChoice(reader, out int alternateDepth) && !reader.IsEmptyElement)
            {
                int depth = reader.Depth;
                while (OoxmlReading.NextChild(reader, depth))
                {
                    RunContent(reader, builder, properties, link, tableDepth);
                }
            }

            LeaveAlternate(reader, alternateDepth);
            return;
        }

        if (!WordReading.IsWord(reader))
        {
            OoxmlReading.Skip(reader);
            return;
        }

        bool shown = properties.Hidden != true && !InFieldInstruction();
        switch (reader.LocalName)
        {
            case "t":
                string text = OoxmlReading.Text(reader);
                if (shown)
                {
                    builder.Append(text, properties, link);
                }

                return;
            case "tab" or "ptab" when shown:
                builder.Append("\t", properties, link);
                break;
            case "br" when shown:
                // A page or column break means nothing in a reflowed view; a plain one breaks the line.
                if (OoxmlReading.Attribute(reader, "type") is null or "textWrapping")
                {
                    builder.Append("\n", properties, link);
                }

                break;
            case "cr" when shown:
                builder.Append("\n", properties, link);
                break;
            case "noBreakHyphen" when shown:
                builder.Append("‑", properties, link);
                break;
            case "sym" when shown:
                // A character of a symbol face: kept when it is a real one, left out when it is in the private use area
                // (Wingdings), where it means nothing in another face.
                if (int.TryParse(OoxmlReading.Attribute(reader, "char"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code) && code is > 0x1F and < 0xE000)
                {
                    builder.Append(((char)code).ToString(), properties, link);
                }

                break;
            case "fldChar":
                Field(OoxmlReading.Attribute(reader, "fldCharType"));
                break;
            case "drawing" when shown:
                Drawing(reader, builder.Anchored, tableDepth);
                return;
            case "pict" when shown:
                Picture(reader, builder.Anchored, tableDepth);
                return;
        }

        OoxmlReading.Skip(reader);   // instrText, delText, notes' references, and the rest
    }

    private void Field(string? type)
    {
        switch (type)
        {
            case "begin":
                _fields.Add(false);
                break;
            case "separate" when _fields.Count > 0:
                _fields[^1] = true;
                break;
            case "end" when _fields.Count > 0:
                _fields.RemoveAt(_fields.Count - 1);
                break;
        }
    }

    /// <summary>Whether some open field has not reached its result yet: its text is the instruction, never shown.</summary>
    private bool InFieldInstruction()
    {
        foreach (bool result in _fields)
        {
            if (!result)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An equation, as its plain text: the letters and signs in order, without the layout.</summary>
    private static void Equation(XmlReader reader, ParagraphBuilder builder, string? link)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        RunProperties properties = builder.BaseRun with { Italic = true };
        int depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t" && !WordReading.IsWord(reader))
            {
                builder.Append(OoxmlReading.Text(reader), properties, link);
            }
        }
    }

    /// <summary>A DrawingML object: its pictures and text boxes, at the size it is drawn.</summary>
    private void Drawing(XmlReader reader, List<DocumentBlock> anchored, int tableDepth)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        double width = 0;
        double height = 0;
        int depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName == "extent" && width == 0)
            {
                width = (OoxmlReading.Number(reader, "cx") ?? 0) * PointsPerEmu;
                height = (OoxmlReading.Number(reader, "cy") ?? 0) * PointsPerEmu;
            }
            else if (reader.LocalName == "blip")
            {
                AddPicture(OoxmlReading.RelationshipAttribute(reader, "embed"), width, height, anchored);
            }
            else if (WordReading.IsWord(reader, "txbxContent"))
            {
                BlockChildren(reader, anchored, tableDepth);
            }
        }
    }

    /// <summary>A VML object (older documents, and every document's fallback): its pictures and text boxes.</summary>
    private void Picture(XmlReader reader, List<DocumentBlock> anchored, int tableDepth)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        double width = 0;
        double height = 0;
        int depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName is "shape" or "rect" or "roundrect" && OoxmlReading.Attribute(reader, "style") is string style)
            {
                width = StyleLength(style, "width");
                height = StyleLength(style, "height");
            }
            else if (reader.LocalName == "imagedata")
            {
                AddPicture(OoxmlReading.RelationshipAttribute(reader, "id"), width, height, anchored);
            }
            else if (WordReading.IsWord(reader, "txbxContent"))
            {
                BlockChildren(reader, anchored, tableDepth);
            }
        }
    }

    /// <summary>A length in a VML style ("width:120.5pt;height:1in"), in points; 0 when absent.</summary>
    internal static double StyleLength(string style, string property)
    {
        foreach (string declaration in style.Split(';'))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0 || !declaration.AsSpan(0, colon).Trim().Equals(property, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ReadOnlySpan<char> value = declaration.AsSpan(colon + 1).Trim();
            int unit = value.Length;
            while (unit > 0 && char.IsAsciiLetter(value[unit - 1]))
            {
                unit--;
            }

            if (!double.TryParse(value[..unit], NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            {
                return 0;
            }

            return value[unit..] switch
            {
                "pt" => number,
                "in" => number * 72,
                "cm" => number * 72 / 2.54,
                "mm" => number * 72 / 25.4,
                "pc" => number * 12,
                _ => number * 0.75,   // px, or no unit
            };
        }

        return 0;
    }

    private void AddPicture(string? relationshipId, double width, double height, List<DocumentBlock> anchored)
    {
        if (relationshipId is null
            || !relationships.TryGetValue(relationshipId, out PartRelationship relationship)
            || relationship.External
            || !relationship.Type.EndsWith(PackageNames.ImageType, StringComparison.Ordinal))
        {
            return;
        }

        if (!_pictures.TryGetValue(relationship.Target, out var picture))
        {
            byte[]? content = _pictureBytes < MaxPicturesBytes
                ? package.ReadBytes(relationship.Target, Math.Min(MaxPictureBytes, MaxPicturesBytes - _pictureBytes))
                : null;
            PictureHeader header = content is null ? default : PictureHeader.Read(content);
            picture = header.Encoding is null ? (default, ReadOnlyMemory<byte>.Empty) : (header, content);
            _pictureBytes += picture.Content.Length;
            _pictures[relationship.Target] = picture;
        }

        anchored.Add(new DocumentImage(picture.Header.Encoding, picture.Content, width, height)
        {
            PixelWidth = picture.Header.Width,
            PixelHeight = picture.Header.Height,
        });
        Counted();
    }

    private string? ExternalLink(string? relationshipId) =>
        relationshipId is not null
        && relationships.TryGetValue(relationshipId, out PartRelationship relationship)
        && relationship.External
        && relationship.Type.EndsWith(PackageNames.HyperlinkType, StringComparison.Ordinal)
            ? relationship.Target
            : null;

    private void Table(XmlReader reader, List<DocumentBlock> into, int tableDepth)
    {
        if (tableDepth >= MaxTableDepth)
        {
            OoxmlReading.Skip(reader);
            return;
        }

        var widths = new List<double>();
        var rows = new List<DocumentTableRow>();
        (string? StyleId, bool? Borders) properties = default;
        TableChildren(reader, widths, rows, ref properties, tableDepth);
        if (rows.Count > 0)
        {
            into.Add(new DocumentTable(widths, rows) { Borders = properties.Borders ?? styles.TableBorders(properties.StyleId) ?? false });
            Counted();
        }
    }

    private void TableChildren(XmlReader reader, List<double> widths, List<DocumentTableRow> rows, ref (string? StyleId, bool? Borders) properties, int tableDepth)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (LeftOut(reader))
            {
                continue;
            }

            if (IsAlternateContent(reader))
            {
                if (EnterChoice(reader, out int alternateDepth))
                {
                    TableChildren(reader, widths, rows, ref properties, tableDepth);
                }

                LeaveAlternate(reader, alternateDepth);
                continue;
            }

            if (!WordReading.IsWord(reader))
            {
                OoxmlReading.Skip(reader);
                continue;
            }

            switch (reader.LocalName)
            {
                case "tblPr":
                    properties = WordStyles.ReadTableProperties(reader);
                    break;
                case "tblGrid":
                    Grid(reader, widths);
                    break;
                case "tr":
                    var cells = new List<DocumentTableCell>();
                    RowChildren(reader, cells, tableDepth);
                    rows.Add(new DocumentTableRow(cells));
                    break;
                case "sdt" or "sdtContent" or "customXml" or "ins" or "moveTo":
                    TableChildren(reader, widths, rows, ref properties, tableDepth);
                    break;
                default:
                    OoxmlReading.Skip(reader);
                    break;
            }
        }
    }

    private static void Grid(XmlReader reader, List<double> widths)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "gridCol"))
            {
                widths.Add((OoxmlReading.Number(reader, "w") ?? 0) * PointsPerTwip);
            }

            OoxmlReading.Skip(reader);
        }
    }

    private void RowChildren(XmlReader reader, List<DocumentTableCell> cells, int tableDepth)
    {
        if (reader.IsEmptyElement)
        {
            return;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (LeftOut(reader))
            {
                continue;
            }

            if (IsAlternateContent(reader))
            {
                if (EnterChoice(reader, out int alternateDepth))
                {
                    RowChildren(reader, cells, tableDepth);
                }

                LeaveAlternate(reader, alternateDepth);
                continue;
            }

            if (!WordReading.IsWord(reader))
            {
                OoxmlReading.Skip(reader);
                continue;
            }

            switch (reader.LocalName)
            {
                case "tc":
                    cells.Add(Cell(reader, tableDepth));
                    break;
                case "sdt" or "sdtContent" or "customXml" or "ins" or "moveTo":
                    RowChildren(reader, cells, tableDepth);
                    break;
                default:
                    OoxmlReading.Skip(reader);
                    break;
            }
        }
    }

    private DocumentTableCell Cell(XmlReader reader, int tableDepth)
    {
        var blocks = new List<DocumentBlock>();
        int span = 1;
        if (!reader.IsEmptyElement)
        {
            int depth = reader.Depth;
            while (OoxmlReading.NextChild(reader, depth))
            {
                if (WordReading.IsWord(reader, "tcPr"))
                {
                    span = CellSpan(reader);
                }
                else
                {
                    Block(reader, blocks, tableDepth + 1);
                }
            }
        }

        return new DocumentTableCell(blocks, span);
    }

    private static int CellSpan(XmlReader reader)
    {
        int span = 1;
        if (reader.IsEmptyElement)
        {
            return span;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "gridSpan"))
            {
                span = Math.Clamp(OoxmlReading.Integer(reader, "val") ?? 1, 1, 63);
            }

            OoxmlReading.Skip(reader);
        }

        return span;
    }
}
