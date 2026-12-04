using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Reads a text body into paragraphs with their formatting resolved through the style chain (docs/adr/0040 §3).
/// </summary>
internal sealed class TextBodyReader(PartLoader parts, ContentBudget budget)
{
    /// <summary>Text a body may hold; past this the rest is left out.</summary>
    internal const int MaxParagraphs = 10_000;

    /// <summary>Single spacing, as a multiple of the size: what a line takes with no spacing given.</summary>
    private const double SingleLine = 1.2;

    private static readonly XNamespace A = DrawingNames.A;

    private readonly Dictionary<XElement, TextProperties?[]> _levels = [];

    /// <summary>
    /// The text in <paramref name="body"/>; null when it has none to show. <paramref name="styles"/> are the list styles
    /// it inherits, the lowest first; <paramref name="bodies"/> its <c>bodyPr</c> and those it inherits, the lowest first.
    /// </summary>
    public SlideText? Read(XElement? body, TextContext context, IReadOnlyList<XElement?> styles, IReadOnlyList<XElement?> bodies)
    {
        if (body is null)
        {
            return null;
        }

        BodyProperties properties = BodyProperties.Empty;
        foreach (XElement? inherited in bodies)
        {
            properties = BodyProperties.Read(inherited).Over(properties);
        }

        double fontScale = properties.FontScale ?? 1;
        double lineReduction = properties.LineReduction ?? 0;
        var paragraphs = new List<DocumentParagraph>();
        var counters = new int[9];
        var schemes = new string?[9];
        bool anyText = false;
        XElement? ownStyle = body.Element(A + "lstStyle");
        foreach (XElement paragraph in body.Elements(A + "p"))
        {
            if (paragraphs.Count >= MaxParagraphs)
            {
                budget.LeftOut();
                break;
            }

            XElement? own = paragraph.Element(A + "pPr");
            int level = Math.Clamp((int)(Emu.Long(own, "lvl") ?? 0), 0, 8);
            // The shape's style gives its text a colour (white on a filled shape) over what the presentation and the
            // master say, but under what the text itself says.
            TextProperties inherited = Level(styles, level);
            if (context.DefaultColor is not null)
            {
                inherited = inherited with { Color = null };
            }

            TextProperties format = TextProperties.ReadParagraph(own).Over(Of(ownStyle, level).Over(inherited));

            var runs = new List<DocumentRun>();
            foreach (XElement piece in paragraph.Elements())
            {
                switch (piece.Name.LocalName)
                {
                    case "r":
                        Add(runs, piece, piece.Element(A + "t")?.Value ?? string.Empty, format, context, fontScale);
                        break;
                    case "fld":
                        string text = piece.Attribute("type")?.Value == "slidenum"
                            ? context.SlideNumber.ToString(CultureInfo.CurrentCulture)
                            : piece.Element(A + "t")?.Value ?? string.Empty;
                        Add(runs, piece, text, format, context, fontScale);
                        break;
                    case "br":
                        Add(runs, piece, "\n", format, context, fontScale);
                        break;
                    default:
                        break;
                }
            }

            TextProperties end = TextProperties.ReadRun(paragraph.Element(A + "endParaRPr")).Over(format);
            double size = (runs.Count > 0 ? runs[0].Size : (end.Size ?? 18) * fontScale);
            bool hasText = HasText(runs);
            anyText |= hasText;
            if (runs.Count == 0)
            {
                // An empty paragraph still takes a line, as high as its end mark's size.
                runs.Add(new DocumentRun(string.Empty, RunStyle.None, size, null));
            }

            string? marker = hasText ? Marker(format, level, counters, schemes) : null;
            if (!hasText || format.Bullet != "auto")
            {
                counters[level] = 0;
                schemes[level] = null;
            }

            for (int deeper = level + 1; deeper < counters.Length; deeper++)
            {
                counters[deeper] = 0;
                schemes[deeper] = null;
            }

            bool rightToLeft = format.RightToLeft ?? false;
            double lineSpacing = (format.LineSpacing ?? (format.LineSpacingPoints is double points ? points / (size * SingleLine) : 1)) * (1 - lineReduction);
            paragraphs.Add(new DocumentParagraph(runs, Alignment(format.Alignment, rightToLeft))
            {
                ListMarker = marker,
                ListLevel = level,
                RightToLeft = rightToLeft,
                Indent = format.MarginLeft ?? 0,
                FirstLineIndent = format.Indent ?? 0,
                LineSpacing = lineSpacing,
                SpaceBefore = format.SpaceBefore ?? (format.SpaceBeforePercent is double before ? before * size * SingleLine : 0),
                SpaceAfter = format.SpaceAfter ?? (format.SpaceAfterPercent is double after ? after * size * SingleLine : 0),
            });
        }

        if (!anyText)
        {
            return null;
        }

        return new SlideText(paragraphs)
        {
            Insets = new SlideInsets(properties.Left ?? 7.2, properties.Top ?? 3.6, properties.Right ?? 7.2, properties.Bottom ?? 3.6),
            Anchor = properties.Anchor switch
            {
                "ctr" => SlideTextAnchor.Center,
                "b" => SlideTextAnchor.Bottom,
                _ => SlideTextAnchor.Top,
            },
            Wrap = properties.Wrap ?? true,
            Rotation = properties.Vertical switch
            {
                "vert" or "eaVert" or "wordArtVertRtl" or "mongolianVert" => 90,
                "vert270" => 270,
                _ => 0,
            },
        };
    }

    /// <summary>A level's properties through the inherited chain: each list style over the ones below it.</summary>
    private TextProperties Level(IReadOnlyList<XElement?> styles, int level)
    {
        TextProperties result = TextProperties.Empty;
        foreach (XElement? style in styles)
        {
            result = Of(style, level).Over(result);
        }

        return result;
    }

    private TextProperties Of(XElement? style, int level)
    {
        if (style is null)
        {
            return TextProperties.Empty;
        }

        if (!_levels.TryGetValue(style, out TextProperties?[]? levels))
        {
            levels = new TextProperties?[9];
            _levels[style] = levels;
        }

        return levels[level] ??= TextProperties.ReadParagraph(style.Element(A + "lvl" + (level + 1).ToString(CultureInfo.InvariantCulture) + "pPr"))
            .Over(TextProperties.ReadParagraph(style.Element(A + "defPPr")));
    }

    private void Add(List<DocumentRun> runs, XElement piece, string text, TextProperties paragraph, TextContext context, double fontScale)
    {
        if (!budget.TakeCharacters(text.Length))
        {
            return;
        }

        XElement? properties = piece.Element(A + "rPr");
        TextProperties format = TextProperties.ReadRun(properties).Over(paragraph);
        string? link = Link(properties, context.Part);
        RunStyle style = RunStyle.None;
        if (format.Bold == true)
        {
            style |= RunStyle.Bold;
        }

        if (format.Italic == true)
        {
            style |= RunStyle.Italic;
        }

        if (format.Underline == true || link is not null)
        {
            style |= RunStyle.Underline;
        }

        if (format.Strikethrough == true)
        {
            style |= RunStyle.Strikethrough;
        }

        if (format.Baseline is double baseline && baseline != 0)
        {
            style |= baseline > 0 ? RunStyle.Superscript : RunStyle.Subscript;
        }

        if (IsMonospace(Face(format.Typeface, context.Colors.Theme)))
        {
            style |= RunStyle.Monospace;
        }

        double size = (format.Size ?? 18) * fontScale;
        if (format.Caps is "all" or "small")
        {
            text = text.ToUpperInvariant();
            size *= format.Caps == "small" ? 0.8 : 1;
        }

        uint? color = (format.Color is { } holder ? context.Colors.ColorIn(holder) : null)
            ?? (link is not null ? context.Colors.Scheme("hlink") : null)
            ?? context.DefaultColor
            ?? context.Colors.Scheme("tx1");
        runs.Add(new DocumentRun(text, style, size, color is uint value ? value & 0xFFFFFF : null) { Link = link });
    }

    private string? Link(XElement? properties, string part)
    {
        string? id = properties?.Element(A + "hlinkClick")?.Attribute(DrawingNames.R + "id")?.Value;
        return id is not null && parts.Relationships(part).TryGetValue(id, out PartRelationship target) && target.External ? target.Target : null;
    }

    private static bool HasText(List<DocumentRun> runs)
    {
        foreach (DocumentRun run in runs)
        {
            if (!string.IsNullOrWhiteSpace(run.Text))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A theme font (<c>+mj-lt</c>, <c>+mn-lt</c>) as its face.</summary>
    private static string? Face(string? typeface, Theme theme) => typeface switch
    {
        "+mj-lt" => theme.MajorFont,
        "+mn-lt" => theme.MinorFont,
        _ => typeface,
    };

    internal static bool IsMonospace(string? face) =>
        face is not null
        && (face.StartsWith("Courier", StringComparison.OrdinalIgnoreCase)
            || face.StartsWith("Consolas", StringComparison.OrdinalIgnoreCase)
            || face.StartsWith("Menlo", StringComparison.OrdinalIgnoreCase)
            || face.StartsWith("Monaco", StringComparison.OrdinalIgnoreCase)
            || face.StartsWith("Cascadia", StringComparison.OrdinalIgnoreCase)
            || face.StartsWith("Lucida Console", StringComparison.OrdinalIgnoreCase)
            || face.EndsWith(" Mono", StringComparison.OrdinalIgnoreCase));

    private static ParagraphAlignment Alignment(string? alignment, bool rightToLeft) => alignment switch
    {
        "ctr" => ParagraphAlignment.Center,
        "just" or "justLow" or "dist" or "thaiDist" => ParagraphAlignment.Justify,
        "r" => rightToLeft ? ParagraphAlignment.Start : ParagraphAlignment.End,
        "l" => rightToLeft ? ParagraphAlignment.End : ParagraphAlignment.Start,
        _ => ParagraphAlignment.Start,
    };

    /// <summary>The paragraph's bullet or number; null for none.</summary>
    private static string? Marker(TextProperties format, int level, int[] counters, string?[] schemes)
    {
        switch (format.Bullet)
        {
            case "char":
                return format.BulletCharacter is { Length: > 0 } character ? Symbol(character, format.BulletFont) : null;
            case "auto":
                string scheme = format.NumberScheme ?? "arabicPeriod";
                counters[level] = schemes[level] == scheme ? counters[level] + 1 : format.NumberStart ?? 1;
                schemes[level] = scheme;
                return Number(counters[level], scheme);
            default:
                return null;
        }
    }

    /// <summary>
    /// Bullets in Symbol and Wingdings are letters of those fonts' own: the common ones as the characters they look
    /// like, the rest as a round bullet.
    /// </summary>
    private static string Symbol(string character, string? font)
    {
        if (font is null || !(font.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) || font.Equals("Symbol", StringComparison.OrdinalIgnoreCase)))
        {
            return character;
        }

        int code = character[0] & 0xFF;   // also the private-use form, F0xx
        return code switch
        {
            0xA7 => "▪",
            0xD8 => "➢",
            0xFC => "✓",
            0x71 => "❑",
            0x6E => "■",
            0x6C => "●",
            0x76 => "❖",
            0xA8 => "◆",
            0xE0 => "➔",
            0xE8 => "➔",
            0x9F => "•",
            0xB7 => "•",
            0x2D => "–",
            _ => "•",
        };
    }

    /// <summary>A number as an automatic list writes it (<c>arabicPeriod</c> is "3.", <c>alphaLcParenR</c> "c)").</summary>
    internal static string Number(int value, string scheme)
    {
        string digits = scheme.StartsWith("alphaLc", StringComparison.Ordinal) ? Letters(value, 'a')
            : scheme.StartsWith("alphaUc", StringComparison.Ordinal) ? Letters(value, 'A')
            : scheme.StartsWith("romanLc", StringComparison.Ordinal) ? Roman(value, lower: true)
            : scheme.StartsWith("romanUc", StringComparison.Ordinal) ? Roman(value, lower: false)
            : value.ToString(CultureInfo.InvariantCulture);
        return scheme.EndsWith("ParenBoth", StringComparison.Ordinal) ? "(" + digits + ")"
            : scheme.EndsWith("ParenR", StringComparison.Ordinal) ? digits + ")"
            : scheme.EndsWith("Plain", StringComparison.Ordinal) ? digits
            : digits + ".";
    }

    private static string Letters(int value, char first)
    {
        var letters = new StringBuilder();
        int n = Math.Max(1, value);
        while (n > 0)
        {
            n--;
            letters.Insert(0, (char)(first + (n % 26)));
            n /= 26;
        }

        return letters.ToString();
    }

    private static string Roman(int value, bool lower)
    {
        if (value is <= 0 or >= 4000)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        ReadOnlySpan<int> values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] numerals = lower
            ? ["m", "cm", "d", "cd", "c", "xc", "l", "xl", "x", "ix", "v", "iv", "i"]
            : ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var roman = new StringBuilder();
        for (int i = 0; i < values.Length; i++)
        {
            while (value >= values[i])
            {
                roman.Append(numerals[i]);
                value -= values[i];
            }
        }

        return roman.ToString();
    }
}
