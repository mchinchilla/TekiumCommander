namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A cell of a <see cref="DocumentTableRow"/>.</summary>
/// <param name="Blocks">What it holds: paragraphs, images, other tables.</param>
/// <param name="ColumnSpan">How many grid columns it covers, at least 1.</param>
public sealed record DocumentTableCell(IReadOnlyList<DocumentBlock> Blocks, int ColumnSpan);
