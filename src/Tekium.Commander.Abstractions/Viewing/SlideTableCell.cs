namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A cell of a <see cref="SlideTableRow"/>, with its style resolved.</summary>
/// <param name="Text">What it holds.</param>
/// <param name="Column">The first grid column it covers, from 0.</param>
/// <param name="ColumnSpan">How many grid columns it covers, at least 1.</param>
/// <param name="RowSpan">How many rows it covers, at least 1.</param>
public sealed record SlideTableCell(SlideText Text, int Column, int ColumnSpan, int RowSpan)
{
    /// <summary>Its background as 0xAARRGGBB; null for none.</summary>
    public uint? Fill { get; init; }

    /// <summary>The line on each side; null where there is none.</summary>
    public SlideOutline? Left { get; init; }

    /// <summary>The line above it.</summary>
    public SlideOutline? Top { get; init; }

    /// <summary>The line on its right.</summary>
    public SlideOutline? Right { get; init; }

    /// <summary>The line below it.</summary>
    public SlideOutline? Bottom { get; init; }
}
