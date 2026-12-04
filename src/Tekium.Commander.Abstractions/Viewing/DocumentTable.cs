namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A table: rows of cells over a grid of columns.</summary>
/// <param name="ColumnWidths">The grid's columns, in points; the app keeps their proportions. May be empty.</param>
/// <param name="Rows">The rows, in order.</param>
public sealed record DocumentTable(IReadOnlyList<double> ColumnWidths, IReadOnlyList<DocumentTableRow> Rows)
{
    /// <summary>Whether its cells are ruled; a table laid out without lines (common for forms and layouts) is not.</summary>
    public bool Borders { get; init; }
}
