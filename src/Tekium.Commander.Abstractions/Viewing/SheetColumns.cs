namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A run of columns with the same width, from <paramref name="First"/> to <paramref name="Last"/> inclusive, from 0.</summary>
/// <param name="First">The first column.</param>
/// <param name="Last">The last column.</param>
/// <param name="Width">Each one's width, in points.</param>
/// <param name="Hidden">Whether they are hidden (drawn with no width).</param>
public readonly record struct SheetColumns(int First, int Last, double Width, bool Hidden);
