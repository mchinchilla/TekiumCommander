using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// The archive being written, as the forward-only <see cref="Stream"/> the zip and gzip writers take. Asynchronous
/// only: the archive may be on a server, and a synchronous write would block a thread on it; one is a bug, and throws.
/// Once abandoned (a step failed, the archive is going to be deleted) it takes and drops whatever is still written.
/// </summary>
internal sealed class OutputStream(IWriteHandle output) : Stream
{
    private long _written;
    private bool _abandoned;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _written;
        set => throw new NotSupportedException();
    }

    /// <summary>From now on writes go nowhere: what a writer flushes while being disposed after a failure.</summary>
    public void Abandon() => _abandoned = true;

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_abandoned || buffer.IsEmpty)
        {
            return;
        }

        WriteResult written = await output.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (written.Value is not Written)
        {
            _abandoned = true;   // what the writer flushes while unwinding goes nowhere
            throw new OutputFailedException(written);
        }

        _written += buffer.Length;
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count)
    {
        if (!_abandoned)
        {
            throw new InvalidOperationException("The archive is written asynchronously only.");
        }
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
