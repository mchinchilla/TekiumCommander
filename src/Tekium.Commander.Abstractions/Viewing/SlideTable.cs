namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A table on a slide, laid out from its element's top left corner.</summary>
/// <param name="ColumnWidths">Each column's width, in points.</param>
/// <param name="Rows">The rows, in order.</param>
public sealed record SlideTable(IReadOnlyList<double> ColumnWidths, IReadOnlyList<SlideTableRow> Rows);
