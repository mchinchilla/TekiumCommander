namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A rectangle of cells, both corners included, from 0.</summary>
public readonly record struct CellRange(int FirstRow, int FirstColumn, int LastRow, int LastColumn);
