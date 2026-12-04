using System.Xml.Linq;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// Reads a table: its grid, its cells' text, and their fills and borders from the cell, over the table style's parts
/// the table turns on (header row, banded rows, first column...) (docs/adr/0040 §3).
/// </summary>
internal sealed class TableReader(TableStyles styles, FillReader fills, TextBodyReader texts)
{
    /// <summary>Cells a table may have; past this its rows are left out.</summary>
    internal const int MaxCells = 10_000;

    private static readonly XNamespace A = DrawingNames.A;

    /// <summary>The bold a header row's style turns on, as a list style the cell's text inherits.</summary>
    private static readonly XElement BoldStyle = new(A + "lstStyle", new XElement(A + "defPPr", new XElement(A + "defRPr", new XAttribute("b", "1"))));

    public SlideTable Read(XElement table, string part, SlideScope scope)
    {
        XElement? properties = table.Element(A + "tblPr");
        XElement? style = styles.Find(properties?.Element(A + "tableStyleId")?.Value);
        bool firstRow = Emu.Flag(properties, "firstRow") ?? false;
        bool lastRow = Emu.Flag(properties, "lastRow") ?? false;
        bool firstColumn = Emu.Flag(properties, "firstCol") ?? false;
        bool lastColumn = Emu.Flag(properties, "lastCol") ?? false;
        bool bandRows = Emu.Flag(properties, "bandRow") ?? false;
        bool bandColumns = Emu.Flag(properties, "bandCol") ?? false;

        var widths = new List<double>();
        foreach (XElement column in table.Element(A + "tblGrid")?.Elements(A + "gridCol") ?? [])
        {
            widths.Add(Emu.PointsOf(column, "w") ?? 0);
        }

        XElement[] rows = [.. table.Elements(A + "tr")];
        var result = new List<SlideTableRow>(rows.Length);
        int cells = 0;
        for (int r = 0; r < rows.Length && cells < MaxCells; r++)
        {
            var row = new List<SlideTableCell>();
            int c = 0;
            foreach (XElement cell in rows[r].Elements(A + "tc"))
            {
                int column = c++;
                if (Emu.Flag(cell, "hMerge") == true || Emu.Flag(cell, "vMerge") == true)
                {
                    continue;   // covered by a merged cell to its left or above
                }

                if (++cells > MaxCells)
                {
                    break;
                }

                // The style's parts that apply, the lowest first: the whole table, bands, then the edges.
                var parts = new List<XElement?>(6) { style?.Element(A + "wholeTbl") };
                if (bandColumns && (column - (firstColumn ? 1 : 0)) % 2 == 0)
                {
                    parts.Add(style?.Element(A + "band1V"));
                }

                if (bandRows && (r - (firstRow ? 1 : 0)) % 2 == 0)
                {
                    parts.Add(style?.Element(A + "band1H"));
                }

                if (firstColumn && column == 0)
                {
                    parts.Add(style?.Element(A + "firstCol"));
                }

                if (lastColumn && column == widths.Count - 1)
                {
                    parts.Add(style?.Element(A + "lastCol"));
                }

                if (lastRow && r == rows.Length - 1)
                {
                    parts.Add(style?.Element(A + "lastRow"));
                }

                if (firstRow && r == 0)
                {
                    parts.Add(style?.Element(A + "firstRow"));
                }

                row.Add(Cell(cell, column, rows.Length, r, widths.Count, parts, part, scope));
            }

            result.Add(new SlideTableRow(Emu.PointsOf(rows[r], "h") ?? 0, row));
        }

        return new SlideTable(widths, result);
    }

    private SlideTableCell Cell(XElement cell, int column, int rowCount, int row, int columnCount, List<XElement?> parts, string part, SlideScope scope)
    {
        XElement? own = cell.Element(A + "tcPr");
        ColorContext colors = scope.Colors;

        uint? fill = null;
        uint? textColor = null;
        bool bold = false;
        SlideOutline? left = null, top = null, right = null, bottom = null;
        foreach (XElement? styled in parts)
        {
            if (styled is null)
            {
                continue;
            }

            if (styled.Element(A + "tcTxStyle") is { } textStyle)
            {
                textColor = colors.ColorIn(textStyle) ?? textColor;
                if (textStyle.Attribute("b")?.Value is { } b)
                {
                    bold = b == "on";
                }
            }

            XElement? cellStyle = styled.Element(A + "tcStyle");
            if (cellStyle?.Element(A + "fill") is { } styleFill)
            {
                fill = Solid(fills.Read(styleFill, colors, part), fill);
            }
            else if (cellStyle?.Element(A + "fillRef") is { } fillRef)
            {
                fill = colors.ColorIn(fillRef) ?? fill;
            }

            XElement? borders = cellStyle?.Element(A + "tcBdr");
            if (borders is not null)
            {
                left = Border(borders, column == 0 ? "left" : "insideV", colors, left);
                right = Border(borders, column == columnCount - 1 ? "right" : "insideV", colors, right);
                top = Border(borders, row == 0 ? "top" : "insideH", colors, top);
                bottom = Border(borders, row == rowCount - 1 ? "bottom" : "insideH", colors, bottom);
            }
        }

        FillChoice ownFill = fills.Read(own, colors, part);
        if (ownFill.Specified)
        {
            fill = Solid(ownFill, null);
        }

        left = OwnBorder(own, "lnL", colors, left);
        right = OwnBorder(own, "lnR", colors, right);
        top = OwnBorder(own, "lnT", colors, top);
        bottom = OwnBorder(own, "lnB", colors, bottom);

        var context = new TextContext(colors, textColor, part, scope.SlideNumber);
        List<XElement?> textStyles = [scope.DefaultTextStyle];
        if (bold)
        {
            textStyles.Add(BoldStyle);
        }

        SlideText text = texts.Read(cell.Element(A + "txBody"), context, textStyles, []) ?? new SlideText([]);
        text = text with
        {
            Insets = new SlideInsets(
                Emu.PointsOf(own, "marL") ?? 7.2,
                Emu.PointsOf(own, "marT") ?? 3.6,
                Emu.PointsOf(own, "marR") ?? 7.2,
                Emu.PointsOf(own, "marB") ?? 3.6),
            Anchor = own?.Attribute("anchor")?.Value switch
            {
                "ctr" => SlideTextAnchor.Center,
                "b" => SlideTextAnchor.Bottom,
                _ => SlideTextAnchor.Top,
            },
        };

        return new SlideTableCell(text, column, (int)Math.Max(1, Emu.Long(cell, "gridSpan") ?? 1), (int)Math.Max(1, Emu.Long(cell, "rowSpan") ?? 1))
        {
            Fill = fill,
            Left = left,
            Top = top,
            Right = right,
            Bottom = bottom,
        };
    }

    /// <summary>A cell's fill as one colour: a gradient as its first stop; a picture is not drawn in a cell.</summary>
    private static uint? Solid(FillChoice choice, uint? fallback) => choice.Fill switch
    {
        SolidFill solid => solid.Color,
        GradientFill gradient => gradient.Stops[0].Color,
        PictureFill => fallback,
        null => choice.Specified ? null : fallback,
    };

    private static SlideOutline? Border(XElement borders, string side, ColorContext colors, SlideOutline? inherited)
    {
        XElement? edge = borders.Element(A + side);
        if (edge is null)
        {
            return inherited;
        }

        if (edge.Element(A + "ln") is { } line)
        {
            return FillReader.Line(line, colors, null, out _);
        }

        if (edge.Element(A + "lnRef") is { } reference)
        {
            long index = Emu.Long(reference, "idx") ?? 0;
            return index >= 1 && index <= colors.Theme.Lines.Count
                ? FillReader.Line(colors.Theme.Lines[(int)index - 1], colors, colors.ColorIn(reference), out _)
                : inherited;
        }

        return inherited;
    }

    private static SlideOutline? OwnBorder(XElement? own, string name, ColorContext colors, SlideOutline? inherited)
    {
        XElement? line = own?.Element(A + name);
        if (line is null)
        {
            return inherited;
        }

        SlideOutline? read = FillReader.Line(line, colors, null, out bool specified);
        return specified ? read : inherited;
    }
}
