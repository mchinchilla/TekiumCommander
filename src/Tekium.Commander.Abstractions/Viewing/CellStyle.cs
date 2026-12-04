namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>How a cell is formatted. Sizes in points; colours as 0xAARRGGBB, null where the sheet's default applies.</summary>
/// <param name="NumberFormat">
/// The number format code in the spreadsheet syntax (<c>#,##0.00</c>, <c>d/m/yyyy</c>, <c>General</c>), with a built-in
/// format already written out. Its separators are the invariant ones; the app writes the user's.
/// </param>
public sealed record CellStyle(string NumberFormat)
{
    /// <summary>Bold, italic, underlined, struck through; superscript and subscript; a fixed-width face.</summary>
    public RunStyle Font { get; init; }

    /// <summary>The font's size; 0 for the sheet's default.</summary>
    public double FontSize { get; init; }

    /// <summary>The text's colour.</summary>
    public uint? Color { get; init; }

    /// <summary>The cell's background.</summary>
    public uint? Fill { get; init; }

    /// <summary>Where the value sits across the cell.</summary>
    public CellAlignment Horizontal { get; init; }

    /// <summary>Where the value sits down the cell.</summary>
    public CellVerticalAlignment Vertical { get; init; }

    /// <summary>Whether text wraps inside the cell instead of running into its neighbours.</summary>
    public bool Wrap { get; init; }

    /// <summary>Indent from the aligned side, in levels of about three characters.</summary>
    public int Indent { get; init; }

    /// <summary>The sides of the cell with a line.</summary>
    public CellBorders Borders { get; init; }
}
