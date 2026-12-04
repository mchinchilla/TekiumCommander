using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// A file being packed, as the <see cref="Stream"/> a zip entry is copied from: exactly <paramref name="size"/> bytes,
/// or <see cref="ContentChanged"/>. Asynchronous only.
/// </summary>
internal sealed class ContentStream(IReadHandle content, long size) : Stream
{
    private long _read;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        ReadResult read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read.Value is not BytesRead bytes)
        {
            throw new ContentFailedException(new ContentNotRead(read));
        }

        _read += bytes.Count;
        if (_read > size || (bytes.Count == 0 && _read < size))
        {
            throw new ContentFailedException(new ContentChanged(size, _read));
        }

        return bytes.Count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new InvalidOperationException("Files are read asynchronously only.");

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
