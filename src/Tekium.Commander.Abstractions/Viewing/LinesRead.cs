namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Lines read from a <see cref="ITextDocument"/>.</summary>
/// <param name="Lines">The lines, without line breaks; empty past the end of the file.</param>
public readonly record struct LinesRead(IReadOnlyList<string> Lines);
