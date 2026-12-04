using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// The compressed archive as the forward-only <see cref="Stream"/> a decompressor reads. The handle it reads through can
/// change between reads: each open of an entry brings its own, and the decompressor's state outlives them
/// (docs/adr/0042 §4). Asynchronous only: a synchronous read would block a thread on a remote archive.
/// </summary>
internal sealed class SourceStream : Stream
{
    private long _position;

    /// <summary>The handle to read through now; set before every use.</summary>
    public IRandomAccessReadHandle? Handle { get; set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        IRandomAccessReadHandle handle = Handle ?? throw new InvalidOperationException("No handle to read the archive through.");
        ReadResult read = await handle.ReadAtAsync(_position, buffer, cancellationToken).ConfigureAwait(false);
        if (read.Value is not BytesRead bytes)
        {
            throw new SourceFailedException(read);
        }

        _position += bytes.Count;
        return bytes.Count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new InvalidOperationException("The archive is read asynchronously only.");

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
