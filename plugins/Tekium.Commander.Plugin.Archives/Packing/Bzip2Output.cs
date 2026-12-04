using System.Diagnostics.CodeAnalysis;
using SharpCompress.Compressors;
using SharpCompress.Compressors.BZip2;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// bzip2 compression onto the archive being written (docs/adr/0043 §6). The library's compressor writes synchronously,
/// a byte at a time: it writes into memory here, and what it produced goes on to the archive asynchronously after each
/// chunk, so no thread waits on a remote archive. Compressing is work for the CPU, and runs where the writer runs. The
/// last block is written when this is disposed; nothing more reaches an archive that was abandoned.
/// </summary>
internal sealed class Bzip2Output : Stream
{
    /// <summary>Fed to the compressor at a time, so a cancellation is seen between chunks.</summary>
    private const int Chunk = 64 * 1024;

    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The archive belongs to the tar writer, which disposes it after this.")]
    private readonly Stream _output;
    private readonly MemoryStream _compressed = new();
    private readonly BZip2Stream _bzip2;
    private bool _disposed;

    /// <param name="output">Where the compressed bytes go; not disposed with this.</param>
    public Bzip2Output(Stream output)
    {
        _output = output;
        _bzip2 = new BZip2Stream(_compressed, CompressionMode.Compress, decompressConcatenated: false);
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (!buffer.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlyMemory<byte> chunk = buffer[..Math.Min(Chunk, buffer.Length)];
            _bzip2.Write(chunk.Span);
            buffer = buffer[chunk.Length..];
            await DrainAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new InvalidOperationException("The archive is written asynchronously only.");

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override void Flush()
    {
    }

    /// <summary>Ends the last block and writes it: the archive is complete after this.</summary>
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _bzip2.Finish();    // compresses the last block into memory; disposing it would also close that memory
        await DrainAsync(CancellationToken.None).ConfigureAwait(false);
        _bzip2.Dispose();
        await _compressed.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _bzip2.Dispose();
            _compressed.Dispose();
        }

        base.Dispose(disposing);
    }

    private async ValueTask DrainAsync(CancellationToken cancellationToken)
    {
        if (_compressed.Length == 0)
        {
            return;
        }

        await _output.WriteAsync(_compressed.GetBuffer().AsMemory(0, (int)_compressed.Length), cancellationToken).ConfigureAwait(false);
        _compressed.SetLength(0);
    }
}
