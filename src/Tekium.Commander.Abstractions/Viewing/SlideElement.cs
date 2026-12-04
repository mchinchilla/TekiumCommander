namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// Something drawn on a slide: a shape, a picture, a line, a text box, a table. Its geometry is drawn in its bounds,
/// filled then outlined, turned and flipped about its centre; then its content on top, turned with it but not flipped.
/// </summary>
/// <param name="X">Where its bounds start from the slide's left edge, in points, before turning.</param>
/// <param name="Y">Where its bounds start from the slide's top edge, in points.</param>
/// <param name="Width">Its bounds' width, in points; 0 for a vertical line.</param>
/// <param name="Height">Its bounds' height, in points; 0 for a horizontal line.</param>
public sealed record SlideElement(double X, double Y, double Width, double Height)
{
    /// <summary>Clockwise, in degrees, about the centre of its bounds.</summary>
    public double Rotation { get; init; }

    /// <summary>Mirrored left to right within its bounds.</summary>
    public bool FlipHorizontal { get; init; }

    /// <summary>Mirrored top to bottom within its bounds.</summary>
    public bool FlipVertical { get; init; }

    /// <summary>Its outline, in its bounds' coordinates; null when nothing but its content is drawn.</summary>
    public SlideGeometry? Geometry { get; init; }

    /// <summary>What fills its geometry; null for nothing.</summary>
    public SlideFill? Fill { get; init; }

    /// <summary>The line around its geometry; null for none.</summary>
    public SlideOutline? Outline { get; init; }

    /// <summary>What it holds on top: text, a table, or an object the app labels.</summary>
    public SlideContent? Content { get; init; }
}
