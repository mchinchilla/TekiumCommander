namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>The file is shown as lines of text.</summary>
/// <param name="Document">The lines; the receiver disposes it.</param>
public readonly record struct TextView(ITextDocument Document);
