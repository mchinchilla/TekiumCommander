namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A piece of a paragraph with one formatting, already resolved from the document's styles.</summary>
/// <param name="Text">The text.</param>
/// <param name="Style">Weight, slant, lines and position.</param>
/// <param name="Size">The size in points; 0 when the document does not say, and the app picks.</param>
/// <param name="Color">The colour as 0xRRGGBB; null for the default.</param>
public readonly record struct DocumentRun(string Text, RunStyle Style, double Size, uint? Color)
{
    /// <summary>Where it links to, when it is a link the document points outside of itself.</summary>
    public string? Link { get; init; }
}
