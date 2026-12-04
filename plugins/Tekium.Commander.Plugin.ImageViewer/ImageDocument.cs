using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>
/// An image described by its headers. Reading the headers consumed the file's first bytes from the handle, which may
/// only read in order; they are kept and given back first, so <see cref="ReadAsync"/> starts at byte 0 on any handle.
/// </summary>
internal sealed class ImageDocument(IReadHandle handle, byte[] prefix, int prefixLength, ImageEncoding encoding, ImageHeader header, long length) : IImageDocument
{
    private int _replayed;

    public ImageEncoding Encoding => encoding;

    public int Width => header.Width;

    public int Height => header.Height;

    public ImageOrientation Orientation => header.Orientation;

    public long Length => length;

    public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<ReadResult>(new Cancelled());
        }

        if (_replayed < prefixLength)
        {
            int count = Math.Min(buffer.Length, prefixLength - _replayed);
            prefix.AsSpan(_replayed, count).CopyTo(buffer.Span);
            _replayed += count;
            return ValueTask.FromResult<ReadResult>(new BytesRead(count));
        }

        return handle.ReadAsync(buffer, cancellationToken);
    }

    public ValueTask DisposeAsync() => handle.DisposeAsync();
}
