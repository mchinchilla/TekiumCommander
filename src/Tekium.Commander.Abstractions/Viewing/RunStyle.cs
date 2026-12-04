namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>How a <see cref="DocumentRun"/> is set, combined.</summary>
[Flags]
public enum RunStyle
{
    /// <summary>Plain.</summary>
    None = 0,
    /// <summary>Bold.</summary>
    Bold = 1,
    /// <summary>Italic.</summary>
    Italic = 2,
    /// <summary>Underlined.</summary>
    Underline = 4,
    /// <summary>Struck through.</summary>
    Strikethrough = 8,
    /// <summary>Raised and smaller.</summary>
    Superscript = 16,
    /// <summary>Lowered and smaller.</summary>
    Subscript = 32,
    /// <summary>In a fixed-width face (the document asked for Courier, Consolas and the like).</summary>
    Monospace = 64,
}
