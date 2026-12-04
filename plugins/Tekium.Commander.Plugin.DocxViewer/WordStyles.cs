using System.Xml;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// The document's styles (<c>styles.xml</c>), resolved through what each is based on: what a paragraph or a run looks
/// like before its own formatting.
/// </summary>
internal sealed class WordStyles
{
    /// <summary>Past this a chain of <c>basedOn</c> is a loop, or near enough.</summary>
    private const int MaxChain = 16;

    private readonly Dictionary<string, WordStyle> _styles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ParagraphProperties Paragraph, RunProperties Run)> _resolved = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _headingLevels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? BasedOn, bool? Borders)> _tables = new(StringComparer.Ordinal);

    /// <summary>No styles at all: a document without <c>styles.xml</c>.</summary>
    internal static readonly WordStyles None = new();

    /// <summary>The formatting every run starts from (<c>w:docDefaults</c>).</summary>
    public RunProperties DefaultRun { get; private set; }

    /// <summary>The formatting every paragraph starts from (<c>w:docDefaults</c>).</summary>
    public ParagraphProperties DefaultParagraph { get; private set; }

    /// <summary>The paragraph style used when a paragraph names none.</summary>
    public string? DefaultParagraphStyle { get; private set; }

    /// <summary>Reads <c>styles.xml</c> to its end.</summary>
    public static WordStyles Read(XmlReader reader)
    {
        var styles = new WordStyles();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || !WordReading.IsWord(reader))
            {
                continue;
            }

            if (reader.LocalName == "rPrDefault")
            {
                styles.DefaultRun = ReadDefaultRun(reader);
            }
            else if (reader.LocalName == "pPrDefault")
            {
                styles.DefaultParagraph = ReadDefaultParagraph(reader);
            }
            else if (reader.LocalName == "style")
            {
                styles.ReadStyle(reader);
            }
        }

        return styles;
    }

    /// <summary>A paragraph style's properties and those of its runs, through what it is based on.</summary>
    public (ParagraphProperties Paragraph, RunProperties Run) Resolve(string? styleId)
    {
        if (styleId is null || !_styles.ContainsKey(styleId))
        {
            return default;
        }

        if (_resolved.TryGetValue(styleId, out var resolved))
        {
            return resolved;
        }

        // From the most basic up, each level over the last.
        var chain = new List<WordStyle>();
        string? id = styleId;
        while (id is not null && chain.Count < MaxChain && _styles.TryGetValue(id, out WordStyle? style))
        {
            chain.Add(style);
            id = style.BasedOn;
        }

        ParagraphProperties paragraph = default;
        RunProperties run = default;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            paragraph = paragraph.With(chain[i].Paragraph);
            run = run.With(chain[i].Run);
        }

        resolved = (paragraph with { StyleId = null }, run with { StyleId = null });
        _resolved[styleId] = resolved;
        return resolved;
    }

    /// <summary>Whether a table style rules its cells, through what it is based on; null when none of them says.</summary>
    public bool? TableBorders(string? styleId)
    {
        for (int i = 0; styleId is not null && i < MaxChain && _tables.TryGetValue(styleId, out var table); i++)
        {
            if (table.Borders is bool borders)
            {
                return borders;
            }

            styleId = table.BasedOn;
        }

        return null;
    }

    /// <summary>
    /// Reads a <c>w:tblPr</c> and consumes it: its style, and whether its borders rule the cells (any line that is not
    /// <c>nil</c> or <c>none</c>); null when it says nothing of borders.
    /// </summary>
    internal static (string? StyleId, bool? Borders) ReadTableProperties(XmlReader reader)
    {
        string? styleId = null;
        bool? borders = null;
        if (reader.IsEmptyElement)
        {
            return (styleId, borders);
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "tblStyle"))
            {
                styleId = OoxmlReading.Attribute(reader, "val");
                OoxmlReading.Skip(reader);
            }
            else if (WordReading.IsWord(reader, "tblBorders") && !reader.IsEmptyElement)
            {
                int bordersDepth = reader.Depth;
                while (OoxmlReading.NextChild(reader, bordersDepth))
                {
                    bool ruled = OoxmlReading.Attribute(reader, "val") is not (null or "nil" or "none");
                    borders = (borders ?? false) || ruled;
                    OoxmlReading.Skip(reader);
                }
            }
            else
            {
                OoxmlReading.Skip(reader);
            }
        }

        return (styleId, borders);
    }

    /// <summary>
    /// 1 to 6 for a heading style: by its outline level, or else by its built-in name ("heading 2", "Title"), which,
    /// unlike its id, is the same in every language. 0 otherwise.
    /// </summary>
    public int HeadingLevel(string? styleId)
    {
        if (styleId is null || !_styles.ContainsKey(styleId))
        {
            return 0;
        }

        if (_headingLevels.TryGetValue(styleId, out int level))
        {
            return level;
        }

        level = 0;
        if (Resolve(styleId).Paragraph.OutlineLevel is >= 0 and < 9 and int outline)
        {
            level = Math.Min(outline + 1, 6);
        }
        else
        {
            string? id = styleId;
            for (int i = 0; id is not null && i < MaxChain && _styles.TryGetValue(id, out WordStyle? style); i++)
            {
                level = NamedLevel(style.Name);
                if (level > 0)
                {
                    break;
                }

                id = style.BasedOn;
            }
        }

        _headingLevels[styleId] = level;
        return level;
    }

    private static int NamedLevel(string? name)
    {
        if (name is null)
        {
            return 0;
        }

        if (name.Equals("Title", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        const string Heading = "heading ";
        return name.Length == Heading.Length + 1
            && name.StartsWith(Heading, StringComparison.OrdinalIgnoreCase)
            && name[^1] is >= '1' and <= '9'
            ? Math.Min(name[^1] - '0', 6)
            : 0;
    }

    private static ParagraphProperties ReadDefaultParagraph(XmlReader reader)
    {
        var paragraph = new ParagraphProperties();
        if (reader.IsEmptyElement)
        {
            return paragraph;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "pPr"))
            {
                paragraph = ParagraphProperties.Read(reader);
            }
            else
            {
                OoxmlReading.Skip(reader);
            }
        }

        return paragraph;
    }

    private static RunProperties ReadDefaultRun(XmlReader reader)
    {
        var run = new RunProperties();
        if (reader.IsEmptyElement)
        {
            return run;
        }

        int depth = reader.Depth;
        while (OoxmlReading.NextChild(reader, depth))
        {
            if (WordReading.IsWord(reader, "rPr"))
            {
                run = RunProperties.Read(reader);
            }
            else
            {
                OoxmlReading.Skip(reader);
            }
        }

        return run;
    }

    private void ReadStyle(XmlReader reader)
    {
        string? type = OoxmlReading.Attribute(reader, "type");
        string? id = OoxmlReading.Attribute(reader, "styleId");
        bool isDefault = OoxmlReading.Attribute(reader, "default") is "1" or "true" or "on";
        string? name = null;
        string? basedOn = null;
        ParagraphProperties paragraph = default;
        RunProperties run = default;
        bool? borders = null;
        if (!reader.IsEmptyElement)
        {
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
                    case "name":
                        name = OoxmlReading.Attribute(reader, "val");
                        OoxmlReading.Skip(reader);
                        break;
                    case "basedOn":
                        basedOn = OoxmlReading.Attribute(reader, "val");
                        OoxmlReading.Skip(reader);
                        break;
                    case "pPr":
                        paragraph = ParagraphProperties.Read(reader);
                        break;
                    case "rPr":
                        run = RunProperties.Read(reader);
                        break;
                    case "tblPr":
                        borders = ReadTableProperties(reader).Borders;
                        break;
                    default:
                        OoxmlReading.Skip(reader);
                        break;
                }
            }
        }

        if (id is not null && type == "table")
        {
            _tables[id] = (basedOn, borders);
            return;
        }

        // Numbering styles format through numbering.xml.
        if (id is null || type is not ("paragraph" or "character"))
        {
            return;
        }

        _styles[id] = new WordStyle(name, basedOn, paragraph, run);
        if (isDefault && type == "paragraph")
        {
            DefaultParagraphStyle = id;
        }
    }
}
