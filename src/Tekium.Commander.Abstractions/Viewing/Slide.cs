namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>One slide: its background, then its elements in the order they are painted.</summary>
/// <param name="Background">What fills the slide behind everything; null for white.</param>
/// <param name="Elements">What is drawn on it, back to front, in slide coordinates.</param>
public sealed record Slide(SlideFill? Background, IReadOnlyList<SlideElement> Elements)
{
    /// <summary>Hidden in a slide show; still part of the file.</summary>
    public bool Hidden { get; init; }

    /// <summary>The speaker's notes; empty when it has none.</summary>
    public IReadOnlyList<DocumentParagraph> Notes { get; init; } = [];
}
