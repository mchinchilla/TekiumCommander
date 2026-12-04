using System.Xml.Linq;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Walks a shape tree (a slide's, a layout's, a master's, a diagram's) into a flat list of elements in slide points,
/// in paint order: placeholders resolved against the layout and master, theme styles applied, groups flattened
/// (docs/adr/0040 §3).
/// </summary>
internal sealed class ShapeTreeReader(PartLoader parts, FillReader fills, TextBodyReader texts, TableReader tables, ContentBudget budget)
{
    /// <summary>Elements one slide may have; past this the rest is left out.</summary>
    internal const int MaxElements = 20_000;

    /// <summary>Groups inside groups: each level is a call, and a file can nest them without end.</summary>
    internal const int MaxDepth = 32;

    private static readonly XNamespace A = DrawingNames.A;
    private static readonly XNamespace P = DrawingNames.P;

    /// <summary>
    /// Adds the shapes of <paramref name="tree"/> to <paramref name="output"/>. A template's (<paramref name="template"/>
    /// not null) placeholders are not drawn: they only lend slides their place and formatting.
    /// </summary>
    public void Read(XElement? tree, string part, SlideScope scope, SlideTemplate? template, List<SlideElement> output)
    {
        if (tree is not null)
        {
            Walk(tree, part, scope, template, [], null, 0, output);
        }
    }

    private void Walk(XElement tree, string part, SlideScope scope, SlideTemplate? template, List<GroupFrame> frames, SlideFill? groupFill, int depth, List<SlideElement> output)
    {
        foreach (XElement child in tree.Elements())
        {
            if (output.Count >= MaxElements)
            {
                budget.LeftOut();
                return;
            }

            switch (child.Name.LocalName)
            {
                case "sp" or "cxnSp":
                    Shape(child, part, scope, template, frames, groupFill, output);
                    break;
                case "pic":
                    Picture(child, part, scope, template, frames, output, null);
                    break;
                case "grpSp" when depth < MaxDepth:
                    Group(child, part, scope, template, frames, groupFill, depth, output);
                    break;
                case "grpSp":
                    budget.LeftOut();
                    break;
                case "graphicFrame":
                    Frame(child, part, scope, template, frames, depth, output);
                    break;
                default:
                    break;   // ink, and what the reader does not know
            }
        }
    }

    private void Group(XElement group, string part, SlideScope scope, SlideTemplate? template, List<GroupFrame> frames, SlideFill? groupFill, int depth, List<SlideElement> output)
    {
        XElement? properties = Child(group, "grpSpPr");
        XElement? transform = properties?.Element(A + "xfrm");
        if (Placement.Read(transform) is not { } bounds)
        {
            return;
        }

        XElement? childOffset = transform!.Element(A + "chOff");
        XElement? childExtent = transform.Element(A + "chExt");
        var frame = new GroupFrame(
            bounds.X, bounds.Y, bounds.Width, bounds.Height,
            Emu.Long(childOffset, "x") ?? bounds.X,
            Emu.Long(childOffset, "y") ?? bounds.Y,
            Emu.Long(childExtent, "cx") ?? bounds.Width,
            Emu.Long(childExtent, "cy") ?? bounds.Height,
            bounds.Rotation, bounds.FlipHorizontal, bounds.FlipVertical);
        FillChoice fill = fills.Read(properties, scope.Colors, part, groupFill: groupFill);
        List<GroupFrame> inner = [frame, .. frames];
        Walk(group, part, scope, template, inner, fill.Specified ? fill.Fill : groupFill, depth + 1, output);
    }

    private void Shape(XElement shape, string part, SlideScope scope, SlideTemplate? template, List<GroupFrame> frames, SlideFill? groupFill, List<SlideElement> output)
    {
        PlaceholderKey? key = PlaceholderKey.Of(shape);
        if (key is not null && template is not null)
        {
            return;
        }

        (XElement? layoutShape, XElement? masterShape) = Inherited(key, scope);
        XElement? own = Child(shape, "spPr");
        XElement? layoutProperties = layoutShape is null ? null : Child(layoutShape, "spPr");
        XElement? masterProperties = masterShape is null ? null : Child(masterShape, "spPr");
        Placement? placed = Placement.Read(own?.Element(A + "xfrm"))
            ?? Placement.Read(layoutProperties?.Element(A + "xfrm"))
            ?? Placement.Read(masterProperties?.Element(A + "xfrm"));
        if (placed is not { } bounds)
        {
            return;
        }

        XElement? style = Child(shape, "style") ?? (layoutShape is null ? null : Child(layoutShape, "style")) ?? (masterShape is null ? null : Child(masterShape, "style"));
        string layoutPart = scope.Layout?.Part ?? part;
        string masterPart = scope.Master?.Part ?? part;

        FillChoice fill = fills.Read(own, scope.Colors, part, groupFill: groupFill);
        if (!fill.Specified)
        {
            fill = fills.Read(layoutProperties, scope.Colors, layoutPart);
        }

        if (!fill.Specified)
        {
            fill = fills.Read(masterProperties, scope.Colors, masterPart);
        }

        if (!fill.Specified)
        {
            fill = StyleFill(style, scope.Colors);
        }

        SlideOutline? line = StyleLine(style, scope.Colors);
        foreach (XElement? properties in (ReadOnlySpan<XElement?>)[masterProperties, layoutProperties, own])
        {
            XElement? ln = properties?.Element(A + "ln");
            if (ln is not null)
            {
                line = FillReader.Line(ln, scope.Colors, StyleColor(style, "lnRef", scope.Colors), out _, line);
            }
        }

        XElement? geometrySource = HasGeometry(own) ? own : HasGeometry(layoutProperties) ? layoutProperties : HasGeometry(masterProperties) ? masterProperties : null;
        Placement onSlide = Place(bounds, frames);
        double width = Emu.Points((long)onSlide.Width);
        double height = Emu.Points((long)onSlide.Height);
        SlideGeometry? geometry = GeometryReader.Read(geometrySource, width, height);
        if (geometry is null && (fill.Fill is not null || line is not null))
        {
            geometry = GeometryReader.Read(new XElement(A + "spPr", new XElement(A + "prstGeom", new XAttribute("prst", "rect"))), width, height);
        }

        XElement? body = Child(shape, "txBody");
        var context = new TextContext(scope.Colors, StyleColor(style, "fontRef", scope.Colors), part, scope.SlideNumber);
        SlideText? text = texts.Read(body, context, TextStyles(key, layoutShape, masterShape, scope, template), Bodies(layoutShape, masterShape, body));
        if (key is not null && text is null)
        {
            return;   // an empty placeholder is only a prompt to type into: a slide show leaves it out, fill and all
        }

        // A diagram's shape may lay its text out in bounds of its own.
        Placement? textBounds = Placement.Read(Child(shape, "txXfrm"));
        if (textBounds is { } separate && text is not null)
        {
            Add(output, onSlide, geometry, fill.Fill, line, null);
            Add(output, Place(separate, frames), null, null, null, text is { } separateText ? (SlideContent)separateText : (SlideContent?)null);
            return;
        }

        Add(output, onSlide, geometry, fill.Fill, line, text is { } shapeText ? (SlideContent)shapeText : (SlideContent?)null);
    }

    private void Picture(XElement picture, string part, SlideScope scope, SlideTemplate? template, List<GroupFrame> frames, List<SlideElement> output, Placement? frameBounds)
    {
        PlaceholderKey? key = PlaceholderKey.Of(picture);
        if (key is not null && template is not null)
        {
            return;
        }

        (XElement? layoutShape, XElement? masterShape) = Inherited(key, scope);
        XElement? own = Child(picture, "spPr");
        Placement? placed = Placement.Read(own?.Element(A + "xfrm"))
            ?? frameBounds
            ?? Placement.Read(layoutShape is null ? null : Child(layoutShape, "spPr")?.Element(A + "xfrm"))
            ?? Placement.Read(masterShape is null ? null : Child(masterShape, "spPr")?.Element(A + "xfrm"));
        if (placed is not { } bounds)
        {
            return;
        }

        Placement onSlide = Place(bounds, frames);
        double width = Emu.Points((long)onSlide.Width);
        double height = Emu.Points((long)onSlide.Height);
        XElement? blip = Child(picture, "blipFill");
        SlideFill? fill = blip is null ? null : fills.Fill(blip, scope.Colors, part);
        XElement? style = Child(picture, "style");
        SlideOutline? line = StyleLine(style, scope.Colors);
        if (own?.Element(A + "ln") is { } ln)
        {
            line = FillReader.Line(ln, scope.Colors, StyleColor(style, "lnRef", scope.Colors), out _, line);
        }

        SlideGeometry? geometry = GeometryReader.Read(HasGeometry(own) ? own : null, width, height)
            ?? GeometryReader.Read(new XElement(A + "spPr", new XElement(A + "prstGeom", new XAttribute("prst", "rect"))), width, height);
        SlideContent? content = fill is null ? new SlideObject(IsMedia(picture) ? SlideObjectKind.Media : SlideObjectKind.Embedded) : (SlideContent?)null;
        Add(output, onSlide, geometry, fill, line, content);
    }

    private void Frame(XElement frame, string part, SlideScope scope, SlideTemplate? template, List<GroupFrame> frames, int depth, List<SlideElement> output)
    {
        PlaceholderKey? key = PlaceholderKey.Of(frame);
        if (key is not null && template is not null)
        {
            return;
        }

        (XElement? layoutShape, _) = Inherited(key, scope);
        Placement? placed = Placement.Read(Child(frame, "xfrm"))
            ?? Placement.Read(layoutShape is null ? null : Child(layoutShape, "spPr")?.Element(A + "xfrm"));
        XElement? data = frame.Element(A + "graphic")?.Element(A + "graphicData");
        if (placed is not { } bounds || data is null)
        {
            return;
        }

        string uri = data.Attribute("uri")?.Value ?? string.Empty;
        Placement onSlide = Place(bounds, frames);
        if (uri.EndsWith("/table", StringComparison.Ordinal) && data.Element(A + "tbl") is { } table)
        {
            Add(output, onSlide, null, null, null, tables.Read(table, part, scope));
            return;
        }

        if (uri.EndsWith("/diagram", StringComparison.Ordinal) && depth < MaxDepth && Diagram(data, part) is { } drawing)
        {
            // A diagram's drawing is laid out in slide units from the frame's corner.
            var frameFrame = new GroupFrame(bounds.X, bounds.Y, bounds.Width, bounds.Height, 0, 0, bounds.Width, bounds.Height, bounds.Rotation, false, false);
            Walk(drawing.Tree, drawing.Part, scope with { }, null, [frameFrame, .. frames], null, depth + 1, output);
            return;
        }

        // An embedded object usually carries a picture of itself to show in its place.
        if (FirstPicture(data) is { } picture)
        {
            Picture(picture, part, scope, null, frames, output, bounds);
            return;
        }

        SlideObjectKind kind = uri.EndsWith("/chart", StringComparison.Ordinal) || uri.Contains("chartex", StringComparison.Ordinal) ? SlideObjectKind.Chart
            : uri.EndsWith("/diagram", StringComparison.Ordinal) ? SlideObjectKind.Diagram
            : SlideObjectKind.Embedded;
        Add(output, onSlide, null, null, null, new SlideObject(kind));
    }

    /// <summary>A diagram's drawing, as the program that made it laid it out: found through its data part.</summary>
    private (XElement Tree, string Part)? Diagram(XElement data, string part)
    {
        XElement? ids = null;
        foreach (XElement child in data.Elements())
        {
            if (child.Name.LocalName == "relIds")
            {
                ids = child;
                break;
            }
        }

        string? dataId = ids?.Attribute(DrawingNames.R + "dm")?.Value;
        Dictionary<string, PartRelationship> relationships = parts.Relationships(part);
        if (dataId is null || !relationships.TryGetValue(dataId, out PartRelationship dataPart) || dataPart.External)
        {
            return null;
        }

        string? drawingId = null;
        foreach (XElement element in parts.Load(dataPart.Target)?.Descendants() ?? [])
        {
            if (element.Name.LocalName == "dataModelExt")
            {
                drawingId = element.Attribute("relId")?.Value;
                break;
            }
        }

        if (drawingId is null || !relationships.TryGetValue(drawingId, out PartRelationship drawingPart) || drawingPart.External)
        {
            return null;
        }

        XElement? tree = parts.Load(drawingPart.Target)?.Element(DrawingNames.Dsp + "spTree");
        return tree is null ? null : (tree, drawingPart.Target);
    }

    private static XElement? FirstPicture(XElement data)
    {
        foreach (XElement element in data.Descendants(P + "pic"))
        {
            return element;
        }

        return null;
    }

    private static bool IsMedia(XElement picture)
    {
        foreach (XElement element in picture.Descendants())
        {
            if (element.Name.LocalName is "videoFile" or "audioFile" or "quickTimeFile")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A slide placeholder's layout and master counterparts; nothing for a shape that is no placeholder.</summary>
    private static (XElement? Layout, XElement? Master) Inherited(PlaceholderKey? key, SlideScope scope)
    {
        if (key is not { } placeholder)
        {
            return (null, null);
        }

        XElement? layout = scope.Layout?.ForSlide(placeholder);
        PlaceholderKey masterKey = layout is null ? placeholder : PlaceholderKey.Of(layout) ?? placeholder;
        XElement? master = scope.Master?.ForLayout(masterKey);
        return (layout, master);
    }

    /// <summary>The list styles a text inherits, the lowest first: the presentation's, the master's, the placeholders'.</summary>
    private static List<XElement?> TextStyles(PlaceholderKey? key, XElement? layoutShape, XElement? masterShape, SlideScope scope, SlideTemplate? template)
    {
        List<XElement?> styles = [scope.DefaultTextStyle];
        if (key is { } placeholder)
        {
            styles.Add(scope.Master?.TextStyle(placeholder.TextStyle));
            styles.Add(ListStyle(masterShape));
            styles.Add(ListStyle(layoutShape));
        }
        else if (template is not null)
        {
            styles.Add(template.TextStyle("otherStyle"));
        }

        return styles;
    }

    private static List<XElement?> Bodies(XElement? layoutShape, XElement? masterShape, XElement? body) =>
        [BodyOf(masterShape), BodyOf(layoutShape), body?.Element(A + "bodyPr")];

    private static XElement? ListStyle(XElement? shape) => shape is null ? null : Child(shape, "txBody")?.Element(A + "lstStyle");

    private static XElement? BodyOf(XElement? shape) => shape is null ? null : Child(shape, "txBody")?.Element(A + "bodyPr");

    private static bool HasGeometry(XElement? properties) =>
        properties?.Element(A + "prstGeom") is not null || properties?.Element(A + "custGeom") is not null;

    /// <summary>A child by local name, in the presentation's namespace or a diagram drawing's.</summary>
    private static XElement? Child(XElement element, string localName) =>
        element.Element(P + localName) ?? element.Element(DrawingNames.Dsp + localName);

    /// <summary>The colour a shape's style pairs with one of its references (<c>fillRef</c>, <c>lnRef</c>, <c>fontRef</c>).</summary>
    private static uint? StyleColor(XElement? style, string reference, ColorContext colors) =>
        colors.ColorIn(style?.Element(A + reference));

    private FillChoice StyleFill(XElement? style, ColorContext colors)
    {
        XElement? reference = style?.Element(A + "fillRef");
        long index = Emu.Long(reference, "idx") ?? 0;
        List<XElement> list = index >= 1001 ? colors.Theme.Backgrounds : colors.Theme.Fills;
        int at = (int)(index >= 1001 ? index - 1001 : index - 1);
        if (reference is null || index == 0 || at < 0 || at >= list.Count)
        {
            return FillChoice.Unspecified;
        }

        return new FillChoice(true, fills.Fill(list[at], colors, colors.Theme.Part, colors.ColorIn(reference)));
    }

    private static SlideOutline? StyleLine(XElement? style, ColorContext colors)
    {
        XElement? reference = style?.Element(A + "lnRef");
        long index = Emu.Long(reference, "idx") ?? 0;
        if (reference is null || index < 1 || index > colors.Theme.Lines.Count)
        {
            return null;
        }

        return FillReader.Line(colors.Theme.Lines[(int)index - 1], colors, colors.ColorIn(reference), out _);
    }

    private static Placement Place(Placement bounds, List<GroupFrame> frames)
    {
        foreach (GroupFrame frame in frames)
        {
            bounds = frame.Apply(bounds);
        }

        return bounds;
    }

    private void Add(List<SlideElement> output, Placement placed, SlideGeometry? geometry, SlideFill? fill, SlideOutline? line, SlideContent? content)
    {
        if (geometry is null && content is null || !budget.TakeElement())
        {
            return;
        }

        output.Add(new SlideElement(Emu.Points((long)placed.X), Emu.Points((long)placed.Y), Emu.Points((long)placed.Width), Emu.Points((long)placed.Height))
        {
            Rotation = placed.Rotation,
            FlipHorizontal = placed.FlipHorizontal,
            FlipVertical = placed.FlipVertical,
            Geometry = geometry,
            Fill = fill,
            Outline = line,
            Content = content,
        });
    }
}
