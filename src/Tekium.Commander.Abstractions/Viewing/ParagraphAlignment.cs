namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>How a paragraph's lines sit, relative to its direction: start is the left in English, the right in Arabic.</summary>
public enum ParagraphAlignment
{
    /// <summary>Against the side the text starts on.</summary>
    Start,
    /// <summary>Centred.</summary>
    Center,
    /// <summary>Against the side the text ends on.</summary>
    End,
    /// <summary>Stretched to both sides, but for the last line.</summary>
    Justify,
}
