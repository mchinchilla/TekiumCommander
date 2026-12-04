namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// One sheet of a <see cref="Workbook"/>. Rows and columns count from 0. Sizes are in points; one the sheet does not
/// set takes the sheet's default.
/// </summary>
/// <param name="Name">The sheet's name, as its tab shows it.</param>
/// <param name="Cells">The cells that hold a value or are formatted, sorted by row and then by column.</param>
public sealed record Worksheet(string Name, ReadOnlyMemory<SheetCell> Cells)
{
    /// <summary>Rows up to the last that holds a cell or is merged.</summary>
    public int RowCount { get; init; }

    /// <summary>Columns up to the last that holds a cell or is merged.</summary>
    public int ColumnCount { get; init; }

    /// <summary>A column's width where the sheet sets none, in points.</summary>
    public double DefaultColumnWidth { get; init; } = 48;

    /// <summary>A row's height where the sheet sets none, in points.</summary>
    public double DefaultRowHeight { get; init; } = 15;

    /// <summary>Columns with their own width, or hidden, as ranges that do not overlap, in order.</summary>
    public IReadOnlyList<SheetColumns> Columns { get; init; } = [];

    /// <summary>Rows with their own height, or hidden, in order.</summary>
    public IReadOnlyList<SheetRow> Rows { get; init; } = [];

    /// <summary>Merged ranges: the first cell's value spans the range.</summary>
    public IReadOnlyList<CellRange> Merged { get; init; } = [];

    /// <summary>Rows kept at the top while the rest scrolls.</summary>
    public int FrozenRows { get; init; }

    /// <summary>Columns kept at the start while the rest scrolls.</summary>
    public int FrozenColumns { get; init; }

    /// <summary>Whether column A is on the right, as in a sheet written in Arabic or Hebrew.</summary>
    public bool RightToLeft { get; init; }

    /// <summary>Whether the grid's lines are drawn.</summary>
    public bool ShowGridLines { get; init; } = true;

    /// <summary>Whether the sheet is hidden in the workbook.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// Whether the sheet had more cells than a viewer holds: then <see cref="Cells"/> stops after a whole row, and the
    /// rows after it are not shown.
    /// </summary>
    public bool Truncated { get; init; }
}
