namespace Tekium.Commander.Core.Diffing;

/// <summary>The runs of lines that differ, in order, apart from one another (docs/adr/0064).</summary>
/// <param name="Hunks">Between two hunks, and before the first and after the last, the lines are equal.</param>
/// <param name="Approximate">
/// The work ran past its budget: a stretch was given as one replacement, still correct but not the shortest.
/// </param>
internal sealed record LineDiffResult(IReadOnlyList<DiffHunk> Hunks, bool Approximate);
