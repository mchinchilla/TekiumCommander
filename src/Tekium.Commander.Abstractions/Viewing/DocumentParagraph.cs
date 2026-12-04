namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A paragraph: runs of text, each with its own formatting.</summary>
/// <param name="Runs">The text, in order; a tab is <c>\t</c> and a line break inside the paragraph <c>\n</c>.</param>
/// <param name="Alignment">How its lines sit, relative to its direction.</param>
public sealed record DocumentParagraph(IReadOnlyList<DocumentRun> Runs, ParagraphAlignment Alignment)
{
    /// <summary>1 to 6 for a heading, 0 for body text.</summary>
    public int HeadingLevel { get; init; }

    /// <summary>The list marker already numbered ("3.", "b)", "•"); empty in a list level that shows none; null outside a list.</summary>
    public string? ListMarker { get; init; }

    /// <summary>How deep in a list (0 is the outermost); the app indents by it.</summary>
    public int ListLevel { get; init; }

    /// <summary>Written right to left (Arabic, Hebrew): its lines start at the right.</summary>
    public bool RightToLeft { get; init; }

    /// <summary>Space above it, in points; null when the document does not say, and the app picks.</summary>
    public double? SpaceBefore { get; init; }

    /// <summary>Space below it, in points; null when the document does not say, and the app picks.</summary>
    public double? SpaceAfter { get; init; }

    /// <summary>
    /// Where its lines start, in points from the side it starts on; null when the document does not say, and the app
    /// indents by <see cref="ListLevel"/>. A list marker hangs before it, by <see cref="FirstLineIndent"/>.
    /// </summary>
    public double? Indent { get; init; }

    /// <summary>How far its first line starts from <see cref="Indent"/>, in points: negative for a hanging marker.</summary>
    public double FirstLineIndent { get; init; }

    /// <summary>The distance between its lines as a multiple of single spacing; null when the document does not say.</summary>
    public double? LineSpacing { get; init; }
}
