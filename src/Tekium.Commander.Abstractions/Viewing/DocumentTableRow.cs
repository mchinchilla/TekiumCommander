namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A row of a <see cref="DocumentTable"/>.</summary>
/// <param name="Cells">Its cells, from the table's start.</param>
public sealed record DocumentTableRow(IReadOnlyList<DocumentTableCell> Cells);
