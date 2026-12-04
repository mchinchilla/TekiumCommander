using System.Xml.Linq;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Reads a presentation's slides, each with what its layout and master give it, into a <see cref="Presentation"/>
/// (docs/adr/0040).
/// </summary>
internal sealed class PresentationReader
{
    /// <summary>Slides a presentation brings in at most.</summary>
    internal const int MaxSlides = 2_000;

    /// <summary>Where a presentation gives no size: the program's default, 10 by 7.5 inches.</summary>
    private const double DefaultWidth = 720;

    private const double DefaultHeight = 540;

    private static readonly XNamespace P = DrawingNames.P;

    private readonly PartLoader _parts;
    private readonly ContentBudget _budget;
    private readonly FillReader _fills;
    private readonly TextBodyReader _texts;
    private readonly ShapeTreeReader _shapes;
    private readonly Dictionary<string, SlideTemplate> _templates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Theme> _themes = new(StringComparer.Ordinal);

    public PresentationReader(OoxmlPackage package, ContentBudget budget)
    {
        _parts = new PartLoader(package);
        _budget = budget;
        _fills = new FillReader(_parts, new PictureStore(package));
        _texts = new TextBodyReader(_parts, budget);
        _shapes = new ShapeTreeReader(_parts, _fills, _texts, new TableReader(new TableStyles(null), _fills, _texts), budget);
    }

    /// <summary>
    /// The presentation whose main part is <paramref name="main"/>; null when cancelled. Its slides may be fewer than
    /// the file's, when some cannot be found.
    /// </summary>
    public Presentation? Read(string main, string formatName, long length, CancellationToken cancellationToken)
    {
        XElement? root = _parts.Load(main);
        XElement? size = root?.Element(P + "sldSz");
        double width = Emu.PointsOf(size, "cx") is double w && w > 0 ? w : DefaultWidth;
        double height = Emu.PointsOf(size, "cy") is double h && h > 0 ? h : DefaultHeight;
        XElement? defaultTextStyle = root?.Element(P + "defaultTextStyle");

        string? stylesPart = _parts.Target(main, DrawingNames.TableStylesType);
        ShapeTreeReader shapes = stylesPart is null
            ? _shapes
            : new ShapeTreeReader(_parts, _fills, _texts, new TableReader(new TableStyles(_parts.Load(stylesPart)), _fills, _texts), _budget);

        Dictionary<string, PartRelationship> relationships = _parts.Relationships(main);
        var slides = new List<Slide>();
        foreach (XElement id in root?.Element(P + "sldIdLst")?.Elements(P + "sldId") ?? [])
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            if (slides.Count >= MaxSlides)
            {
                _budget.LeftOut();
                break;
            }

            string? relationship = id.Attribute(DrawingNames.R + "id")?.Value;
            if (relationship is null
                || !relationships.TryGetValue(relationship, out PartRelationship target)
                || target.External
                || _parts.Load(target.Target) is not { } slide)
            {
                continue;
            }

            slides.Add(Slide(target.Target, slide, slides.Count + 1, defaultTextStyle, shapes));
        }

        return new Presentation(formatName, length, width, height, slides) { Incomplete = _budget.Truncated || _parts.SkippedLarge };
    }

    private Slide Slide(string part, XElement root, int number, XElement? defaultTextStyle, ShapeTreeReader shapes)
    {
        SlideTemplate? layout = Template(_parts.Target(part, DrawingNames.SlideLayoutType));
        SlideTemplate? master = layout?.Master;
        Theme theme = master is null ? Theme.Default : ThemeOf(master.Part);
        ColorContext colors = new ColorContext(theme, ColorContext.ReadMap(master?.Root.Element(P + "clrMap")))
            .Override(layout?.Root.Element(P + "clrMapOvr"))
            .Override(root.Element(P + "clrMapOvr"));
        var scope = new SlideScope(colors, layout, master, defaultTextStyle, number);

        SlideFill? background = Background(root, part, colors)
            ?? (layout is null ? null : Background(layout.Root, layout.Part, colors))
            ?? (master is null ? null : Background(master.Root, master.Part, colors))
            ?? (colors.Scheme("bg1") is uint paper ? new SolidFill(paper) : (SlideFill?)null);

        // A slide can hide its layout's and master's shapes; a layout, its master's.
        bool showsTemplates = Emu.Flag(root, "showMasterSp") ?? true;
        var elements = new List<SlideElement>();
        if (master is not null && showsTemplates && (layout?.ShowsMasterShapes ?? true))
        {
            shapes.Read(master.Tree, master.Part, scope, master, elements);
        }

        if (layout is not null && showsTemplates)
        {
            shapes.Read(layout.Tree, layout.Part, scope, layout, elements);
        }

        shapes.Read(root.Element(P + "cSld")?.Element(P + "spTree"), part, scope, null, elements);
        return new Slide(background, elements)
        {
            Hidden = Emu.Flag(root, "show") == false,
            Notes = Notes(part, colors, number),
        };
    }

    /// <summary>A background, when the part gives one: its own fill, or one of the theme's by reference.</summary>
    private SlideFill? Background(XElement root, string part, ColorContext colors)
    {
        XElement? background = root.Element(P + "cSld")?.Element(P + "bg");
        if (background?.Element(P + "bgPr") is { } properties)
        {
            FillChoice choice = _fills.Read(properties, colors, part);
            return choice.Specified ? choice.Fill : null;
        }

        if (background?.Element(P + "bgRef") is { } reference)
        {
            long index = Emu.Long(reference, "idx") ?? 0;
            List<XElement> list = index >= 1001 ? colors.Theme.Backgrounds : colors.Theme.Fills;
            int at = (int)(index >= 1001 ? index - 1001 : index - 1);
            uint? color = colors.ColorIn(reference);
            return at >= 0 && at < list.Count ? _fills.Fill(list[at], colors, colors.Theme.Part, color)
                : color is uint solid ? new SolidFill(solid) : (SlideFill?)null;
        }

        return null;
    }

    /// <summary>The speaker notes: the text of the notes page's body placeholder.</summary>
    private List<DocumentParagraph> Notes(string slidePart, ColorContext colors, int number)
    {
        if (_parts.Target(slidePart, DrawingNames.NotesSlideType) is not { } notesPart
            || _parts.Load(notesPart)?.Element(P + "cSld")?.Element(P + "spTree") is not { } tree)
        {
            return [];
        }

        foreach (XElement shape in tree.Elements(P + "sp"))
        {
            if (PlaceholderKey.Of(shape) is { Type: "body" }
                && _texts.Read(shape.Element(P + "txBody"), new TextContext(colors, null, notesPart, number), [], []) is { } text)
            {
                return [.. text.Paragraphs];
            }
        }

        return [];
    }

    /// <summary>A layout and its master, each read once; null when the file has no such part.</summary>
    private SlideTemplate? Template(string? layoutPart)
    {
        if (layoutPart is null)
        {
            return null;
        }

        if (_templates.TryGetValue(layoutPart, out SlideTemplate? layout))
        {
            return layout;
        }

        if (_parts.Load(layoutPart) is not { } root)
        {
            return null;
        }

        SlideTemplate? master = null;
        if (_parts.Target(layoutPart, DrawingNames.SlideMasterType) is { } masterPart)
        {
            if (!_templates.TryGetValue(masterPart, out master) && _parts.Load(masterPart) is { } masterRoot)
            {
                master = new SlideTemplate(masterPart, masterRoot, null);
                _templates[masterPart] = master;
            }
        }

        layout = new SlideTemplate(layoutPart, root, master);
        _templates[layoutPart] = layout;
        return layout;
    }

    private Theme ThemeOf(string masterPart)
    {
        if (_parts.Target(masterPart, DrawingNames.ThemeType) is not { } themePart)
        {
            return Theme.Default;
        }

        if (!_themes.TryGetValue(themePart, out Theme? theme))
        {
            theme = _parts.Load(themePart) is { } root ? Theme.Read(root, themePart) : Theme.Default;
            _themes[themePart] = theme;
        }

        return theme;
    }
}
