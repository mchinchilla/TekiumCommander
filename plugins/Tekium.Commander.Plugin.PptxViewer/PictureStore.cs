using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Plugin.Ooxml;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// The presentation's pictures, each read once by its part name: a logo on the master is one picture on every slide,
/// decoded once by the app (docs/adr/0040 §2).
/// </summary>
internal sealed class PictureStore(OoxmlPackage package)
{
    /// <summary>One picture larger than this is not kept: the app shows its place empty.</summary>
    internal const long MaxPictureBytes = 32L * 1024 * 1024;

    /// <summary>All the pictures kept, together.</summary>
    internal const long MaxPicturesBytes = 256L * 1024 * 1024;

    private readonly Dictionary<string, DocumentImage> _pictures = new(StringComparer.Ordinal);
    private long _bytes;

    /// <summary>The picture at a part; one that cannot be decoded or was not kept has no encoding.</summary>
    public DocumentImage Get(string partName)
    {
        if (_pictures.TryGetValue(partName, out DocumentImage? image))
        {
            return image;
        }

        byte[]? content = _bytes < MaxPicturesBytes ? package.ReadBytes(partName, Math.Min(MaxPictureBytes, MaxPicturesBytes - _bytes)) : null;
        PictureHeader header = content is null ? default : PictureHeader.Read(content);
        if (header.Encoding is null)
        {
            content = null;
        }

        _bytes += content?.Length ?? 0;

        // A picture's size on a slide is its element's; its own, at 96 pixels an inch, matters only when it is tiled.
        image = new DocumentImage(header.Encoding, content ?? ReadOnlyMemory<byte>.Empty, header.Width * 0.75, header.Height * 0.75)
        {
            PixelWidth = header.Width,
            PixelHeight = header.Height,
        };
        _pictures[partName] = image;
        return image;
    }
}
