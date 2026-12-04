using System.Globalization;
using System.Xml.Linq;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// A paragraph's and its runs' properties at one list level, each null where this level of the style chain says
/// nothing: the presentation's defaults, the master's text styles, the master's and the layout's placeholder, the
/// shape, the paragraph, the run. <see cref="Over"/> lays one level on the one below it.
/// </summary>
internal sealed record TextProperties
{
    private static readonly XNamespace A = DrawingNames.A;

    public static readonly TextProperties Empty = new();

    public string? Alignment { get; init; }

    public double? MarginLeft { get; init; }

    public double? Indent { get; init; }

    /// <summary>Line spacing as a multiple of single.</summary>
    public double? LineSpacing { get; init; }

    /// <summary>Line spacing in points, when given so.</summary>
    public double? LineSpacingPoints { get; init; }

    public double? SpaceBefore { get; init; }

    public double? SpaceBeforePercent { get; init; }

    public double? SpaceAfter { get; init; }

    public double? SpaceAfterPercent { get; init; }

    public bool? RightToLeft { get; init; }

    /// <summary><c>none</c>, <c>char</c> or <c>auto</c>.</summary>
    public string? Bullet { get; init; }

    public string? BulletCharacter { get; init; }

    public string? BulletFont { get; init; }

    public string? NumberScheme { get; init; }

    public int? NumberStart { get; init; }

    public double? Size { get; init; }

    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public bool? Underline { get; init; }

    public bool? Strikethrough { get; init; }

    /// <summary>Raised (positive) or lowered, as a fraction of the size.</summary>
    public double? Baseline { get; init; }

    /// <summary><c>all</c>, <c>small</c> or <c>none</c>.</summary>
    public string? Caps { get; init; }

    /// <summary>The element that holds the run's colour (<c>solidFill</c>): resolved against the slide's colour map.</summary>
    public XElement? Color { get; init; }

    public string? Typeface { get; init; }

    /// <summary>This level's properties where it has them, the lower level's elsewhere.</summary>
    public TextProperties Over(TextProperties lower) => new()
    {
        Alignment = Alignment ?? lower.Alignment,
        MarginLeft = MarginLeft ?? lower.MarginLeft,
        Indent = Indent ?? lower.Indent,
        LineSpacing = LineSpacing ?? (LineSpacingPoints is null ? lower.LineSpacing : null),
        LineSpacingPoints = LineSpacingPoints ?? (LineSpacing is null ? lower.LineSpacingPoints : null),
        SpaceBefore = SpaceBefore ?? (SpaceBeforePercent is null ? lower.SpaceBefore : null),
        SpaceBeforePercent = SpaceBeforePercent ?? (SpaceBefore is null ? lower.SpaceBeforePercent : null),
        SpaceAfter = SpaceAfter ?? (SpaceAfterPercent is null ? lower.SpaceAfter : null),
        SpaceAfterPercent = SpaceAfterPercent ?? (SpaceAfter is null ? lower.SpaceAfterPercent : null),
        RightToLeft = RightToLeft ?? lower.RightToLeft,
        Bullet = Bullet ?? lower.Bullet,
        BulletCharacter = Bullet is null ? BulletCharacter ?? lower.BulletCharacter : BulletCharacter,
        BulletFont = BulletFont ?? lower.BulletFont,
        NumberScheme = Bullet is null ? NumberScheme ?? lower.NumberScheme : NumberScheme,
        NumberStart = Bullet is null ? NumberStart ?? lower.NumberStart : NumberStart,
        Size = Size ?? lower.Size,
        Bold = Bold ?? lower.Bold,
        Italic = Italic ?? lower.Italic,
        Underline = Underline ?? lower.Underline,
        Strikethrough = Strikethrough ?? lower.Strikethrough,
        Baseline = Baseline ?? lower.Baseline,
        Caps = Caps ?? lower.Caps,
        Color = Color ?? lower.Color,
        Typeface = Typeface ?? lower.Typeface,
    };

    /// <summary>A level (<c>lvl1pPr</c>) or a paragraph's <c>pPr</c>, with its default run properties.</summary>
    public static TextProperties ReadParagraph(XElement? paragraph)
    {
        if (paragraph is null)
        {
            return Empty;
        }

        TextProperties run = ReadRun(paragraph.Element(A + "defRPr"));
        XElement? lineSpacing = paragraph.Element(A + "lnSpc");
        XElement? before = paragraph.Element(A + "spcBef");
        XElement? after = paragraph.Element(A + "spcAft");
        (string? bullet, string? character, string? scheme, int? start) = Bullets(paragraph);
        return run with
        {
            Alignment = paragraph.Attribute("algn")?.Value,
            MarginLeft = Emu.PointsOf(paragraph, "marL"),
            Indent = Emu.PointsOf(paragraph, "indent"),
            LineSpacing = Emu.Fraction(lineSpacing?.Element(A + "spcPct"), "val"),
            LineSpacingPoints = Hundredths(lineSpacing?.Element(A + "spcPts")),
            SpaceBefore = Hundredths(before?.Element(A + "spcPts")),
            SpaceBeforePercent = Emu.Fraction(before?.Element(A + "spcPct"), "val"),
            SpaceAfter = Hundredths(after?.Element(A + "spcPts")),
            SpaceAfterPercent = Emu.Fraction(after?.Element(A + "spcPct"), "val"),
            RightToLeft = Emu.Flag(paragraph, "rtl"),
            Bullet = bullet,
            BulletCharacter = character,
            BulletFont = paragraph.Element(A + "buFont")?.Attribute("typeface")?.Value,
            NumberScheme = scheme,
            NumberStart = start,
        };
    }

    /// <summary>A run's <c>rPr</c>, <c>defRPr</c> or <c>endParaRPr</c>.</summary>
    public static TextProperties ReadRun(XElement? run)
    {
        if (run is null)
        {
            return Empty;
        }

        string? underline = run.Attribute("u")?.Value;
        string? strike = run.Attribute("strike")?.Value;
        return new TextProperties
        {
            Size = Emu.Long(run, "sz") is long size ? size / 100.0 : null,
            Bold = Emu.Flag(run, "b"),
            Italic = Emu.Flag(run, "i"),
            Underline = underline is null ? null : underline != "none",
            Strikethrough = strike is null ? null : strike != "noStrike",
            Baseline = Emu.Fraction(run, "baseline"),
            Caps = run.Attribute("cap")?.Value,
            Color = run.Element(A + "solidFill"),
            Typeface = run.Element(A + "latin")?.Attribute("typeface")?.Value,
        };
    }

    private static double? Hundredths(XElement? points) => Emu.Long(points, "val") is long value ? value / 100.0 : null;

    private static (string? Bullet, string? Character, string? Scheme, int? Start) Bullets(XElement paragraph)
    {
        if (paragraph.Element(A + "buNone") is not null)
        {
            return ("none", null, null, null);
        }

        if (paragraph.Element(A + "buChar") is { } character)
        {
            return ("char", character.Attribute("char")?.Value, null, null);
        }

        if (paragraph.Element(A + "buAutoNum") is { } number)
        {
            int? start = number.Attribute("startAt")?.Value is { } text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int at) ? at : null;
            return ("auto", null, number.Attribute("type")?.Value ?? "arabicPeriod", start);
        }

        return (null, null, null, null);
    }
}
