namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Lines known so far.</summary>
/// <param name="LineCount">How many. A file ending in a line break has no empty line after it; an empty file has none.</param>
/// <param name="IsComplete">Whether the whole file was indexed, so <paramref name="LineCount"/> is final.</param>
public readonly record struct TextIndexed(int LineCount, bool IsComplete);
