using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// An image described from its headers, with its encoded content for the app to decode (docs/adr/0036 §1). Its size
/// comes from the headers, so the app can refuse an image too large to decode before reading it.
/// </summary>
public interface IImageDocument : IAsyncDisposable
{
    /// <summary>How the content is encoded: the app picks its decoder by it.</summary>
    ImageEncoding Encoding { get; }

    /// <summary>Width in pixels as stored, before <see cref="Orientation"/>.</summary>
    int Width { get; }

    /// <summary>Height in pixels as stored, before <see cref="Orientation"/>.</summary>
    int Height { get; }

    /// <summary>How to turn the stored pixels to show them upright.</summary>
    ImageOrientation Orientation { get; }

    /// <summary>The file's length in bytes.</summary>
    long Length { get; }

    /// <summary>Reads the encoded file in order, from its first byte.</summary>
    /// <param name="buffer">Where to put the next bytes.</param>
    /// <param name="cancellationToken">Cancels the read; the result is then <see cref="Listing.Cancelled"/>.</param>
    /// <returns><see cref="BytesRead"/> with zero at the end.</returns>
    ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
}
