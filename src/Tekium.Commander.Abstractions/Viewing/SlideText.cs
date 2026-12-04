namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Text laid out in an element's bounds, less its insets.</summary>
/// <param name="Paragraphs">The text, in order; sizes already scaled to fit when the file asked for it.</param>
public sealed record SlideText(IReadOnlyList<DocumentParagraph> Paragraphs)
{
    /// <summary>Space between the bounds and the text on each side, in points.</summary>
    public SlideInsets Insets { get; init; } = new(7.2, 3.6, 7.2, 3.6);

    /// <summary>Where the text sits when it is shorter than the bounds.</summary>
    public SlideTextAnchor Anchor { get; init; }

    /// <summary>Whether lines break at the bounds' width; when not, a line runs on as long as it is.</summary>
    public bool Wrap { get; init; } = true;

    /// <summary>Turned a quarter clockwise (270: a quarter counter-clockwise); 0 for text that reads across.</summary>
    public int Rotation { get; init; }
}
