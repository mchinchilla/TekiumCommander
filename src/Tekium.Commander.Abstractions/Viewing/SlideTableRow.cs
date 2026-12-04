namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A row of a <see cref="SlideTable"/>.</summary>
/// <param name="Height">Its least height, in points: it grows to fit its text.</param>
/// <param name="Cells">Its cells, from the table's start; a cell covered by a merge is not there.</param>
public sealed record SlideTableRow(double Height, IReadOnlyList<SlideTableCell> Cells);
