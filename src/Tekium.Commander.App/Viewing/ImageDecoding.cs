using Avalonia.Media.Imaging;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// Decodes an image with the renderer's codec, within a memory budget (docs/adr/0036 §4). Runs on the pool: decoding a
/// large photo takes tens of milliseconds.
/// </summary>
internal static class ImageDecoding
{
    /// <summary>Pixels decoded at full size: 160 MB of bitmap. A 48 MP phone photo fits.</summary>
    internal const long FullSizePixels = 50_000_000;

    /// <summary>
    /// Past this, the image is not decoded at all. A PNG is decoded whole before it is reduced: at this size the
    /// process peaks near 800 MB while it decodes (docs/adr/0036 §4).
    /// </summary>
    internal const long MaxPixels = 100_000_000;

    /// <summary>Past this, the file is not read: it is held in memory while it decodes.</summary>
    internal const long MaxFileBytes = 256L * 1024 * 1024;

    /// <summary>Whether an image of this size and file length is within what the viewer decodes.</summary>
    public static bool Fits(int width, int height, long length) => (long)width * height <= MaxPixels && length <= MaxFileBytes;

    /// <summary>
    /// Decodes <paramref name="content"/>, reduced to <see cref="FullSizePixels"/> when larger. The size given is the
    /// stored one, from the headers.
    /// </summary>
    public static ImageDecodeResult Decode(byte[] content, int width, int height)
    {
        using var stream = new MemoryStream(content, writable: false);
        long pixels = (long)width * height;
        // The bitmap goes to the caller with the result.
#pragma warning disable CA2000
        try
        {
            if (pixels <= FullSizePixels)
            {
                return new DecodedImage(new Bitmap(stream));
            }

            int reducedWidth = Math.Max(1, (int)(width * Math.Sqrt((double)FullSizePixels / pixels)));
            return new DecodedImage(Bitmap.DecodeToWidth(stream, reducedWidth, BitmapInterpolationMode.HighQuality));
        }
        catch (ArgumentException exception)
        {
            // Avalonia's only way of saying the codec made nothing of the bytes ("Unable to load bitmap from provided
            // data"): the boundary with a library that has no other, as with DeflateStream in the zip reader (ADR 0017).
            return new ImageUndecodable(exception.Message);
        }
#pragma warning restore CA2000
    }

    /// <summary>
    /// Decodes <paramref name="content"/> to <paramref name="width"/> pixels across, keeping its proportions: a picture
    /// in a document is shown at the size the document gives it, never at the size it was stored.
    /// </summary>
    public static ImageDecodeResult DecodeToWidth(ReadOnlyMemory<byte> content, int width)
    {
        using var stream = new MemoryStream(content.ToArray(), writable: false);
        // The bitmap goes to the caller with the result.
#pragma warning disable CA2000
        try
        {
            return new DecodedImage(Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality));
        }
        catch (ArgumentException exception)
        {
            // As in Decode: the codec's only way of saying it made nothing of the bytes.
            return new ImageUndecodable(exception.Message);
        }
#pragma warning restore CA2000
    }
}
