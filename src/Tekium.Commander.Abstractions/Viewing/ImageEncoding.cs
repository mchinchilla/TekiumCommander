namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// How an <see cref="IImageDocument"/>'s content is encoded: the formats the app decodes itself (docs/adr/0036 §1). A
/// format outside this list comes with a plugin that decodes it.
/// </summary>
public enum ImageEncoding
{
    /// <summary>PNG.</summary>
    Png,

    /// <summary>JPEG (JFIF or EXIF).</summary>
    Jpeg,

    /// <summary>GIF 87a or 89a; the first frame is shown.</summary>
    Gif,

    /// <summary>Windows bitmap.</summary>
    Bmp,

    /// <summary>WebP, lossy or lossless.</summary>
    WebP,

    /// <summary>Windows icon; the largest image is shown.</summary>
    Ico,
}
