namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A row with its own height.</summary>
/// <param name="Row">From 0.</param>
/// <param name="Height">In points.</param>
/// <param name="Hidden">Whether it is hidden (drawn with no height).</param>
public readonly record struct SheetRow(int Row, double Height, bool Hidden);
