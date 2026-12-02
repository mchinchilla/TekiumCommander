using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// A byte range of the archive as a stream, for <see cref="System.IO.Compression.DeflateStream"/>. Asynchronous only.
/// A failed read ends the stream and is kept in <see cref="Failure"/>, so it reaches the caller as a result instead
/// of an exception.
/// </summary>
internal sealed class ContainerRangeStream(IRandomAccessReadHandle handle, long start, long length) : Stream
{
    private long _position;

    /// <summary>Why the stream ended early, if it did.</summary>
    public ReadResult? Failure { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        long remaining = length - _position;
        if (remaining <= 0 || Failure is not null || buffer.Length == 0)
        {
            return 0;
        }

        Memory<byte> slice = buffer[..(int)Math.Min(buffer.Length, remaining)];
        ReadResult read = await handle.ReadAtAsync(start + _position, slice, cancellationToken).ConfigureAwait(false);
        if (read.Value is BytesRead bytes)
        {
            _position += bytes.Count;
            return bytes.Count;
        }

        Failure = read;
        return 0;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <summary>Synchronous reads would block on another provider's I/O: the decompressor only reads asynchronously.</summary>
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
