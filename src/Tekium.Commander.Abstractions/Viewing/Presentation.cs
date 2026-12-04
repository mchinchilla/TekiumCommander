namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// A presentation's slides, each already a flat list of what to draw (docs/adr/0040 §2): masters, layouts, groups
/// and themes resolved by the plugin. Only contract types, strings and arrays: the plugin's context can be unloaded
/// while the app still shows it.
/// </summary>
/// <param name="FormatName">The format, as the footer shows it ("PPTX"): an identifier, never translated.</param>
/// <param name="Length">The file's length in bytes.</param>
/// <param name="Width">A slide's width, in points.</param>
/// <param name="Height">A slide's height, in points.</param>
/// <param name="Slides">The slides, in the presentation's order.</param>
public sealed record Presentation(string FormatName, long Length, double Width, double Height, IReadOnlyList<Slide> Slides)
{
    /// <summary>Whether some of the file was left out: it holds more slides, shapes, text or parts than a viewer keeps.</summary>
    public bool Incomplete { get; init; }
}
