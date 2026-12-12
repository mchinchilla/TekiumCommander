namespace Tekium.Commander.Core.Diffing;

/// <summary>One row of the side-by-side view (docs/adr/0064): a line of each file, -1 where a side has none.</summary>
internal readonly record struct DiffRow(int Left, int Right, DiffRowKind Kind);
