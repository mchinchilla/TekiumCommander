namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// A picture stretched over the filled area, or repeated. The same picture used on many slides (a logo on the master)
/// is one <see cref="DocumentImage"/>: the app decodes it once.
/// </summary>
/// <param name="Image">The picture, encoded as stored.</param>
public sealed record PictureFill(DocumentImage Image)
{
    /// <summary>What of the picture is shown, as fractions of its size cut from each side; may be negative.</summary>
    public SlideInsets Crop { get; init; }

    /// <summary>Repeated at its own size instead of stretched.</summary>
    public bool Tiled { get; init; }

    /// <summary>From 0, invisible, to 1, opaque.</summary>
    public double Opacity { get; init; } = 1;
}
