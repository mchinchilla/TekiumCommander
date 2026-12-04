namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>A picture in the document, encoded as stored; the app decodes it when it shows it.</summary>
/// <param name="Encoding">How it is encoded; null when the app cannot decode it (EMF, WMF, TIFF), or it was not kept.</param>
/// <param name="Content">The encoded picture; empty when <paramref name="Encoding"/> is null.</param>
/// <param name="Width">Its width in the document, in points.</param>
/// <param name="Height">Its height in the document, in points.</param>
public sealed record DocumentImage(ImageEncoding? Encoding, ReadOnlyMemory<byte> Content, double Width, double Height)
{
    /// <summary>Its width in pixels as stored, from its header: the app refuses one too large before decoding it.</summary>
    public int PixelWidth { get; init; }

    /// <summary>Its height in pixels as stored, from its header.</summary>
    public int PixelHeight { get; init; }
}
