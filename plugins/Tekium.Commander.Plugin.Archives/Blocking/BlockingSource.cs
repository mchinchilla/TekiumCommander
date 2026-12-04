using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Plugin.Archives.Compressed;

namespace Tekium.Commander.Plugin.Archives.Blocking;

/// <summary>
/// The archive as the seekable, synchronous <see cref="Stream"/> the compression library reads (docs/adr/0043 §2). Used
/// only on a <see cref="BlockingWorker"/>'s thread, whose waiting on the asynchronous read is the point of that thread.
/// The handle and the token change between calls: each open of an entry brings its own, and the library's state
/// outlives them. Buffered, because the bzip2 decoder reads a byte at a time. A read that does not return bytes is
/// thrown as <see cref="SourceFailedException"/> and turned back into its result by whoever called the library.
/// </summary>
internal sealed class BlockingSource : Stream
{
    private const int BufferLength = 64 * 1024;

    private readonly byte[] _buffer = new byte[BufferLength];
    private long _bufferStart;
    private int _bufferCount;
    private long _position;

    /// <summary>The handle to read through now; set before every call into the library.</summary>
    public IRandomAccessReadHandle? Handle { get; set; }

    /// <summary>Cancels the reads of the call in progress.</summary>
    public CancellationToken Token { get; set; }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => Current.Length;

    public override long Position
    {
        get => _position;
        set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    private IRandomAccessReadHandle Current => Handle ?? throw new InvalidOperationException("No handle to read the archive through.");

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        if (_position < _bufferStart || _position >= _bufferStart + _bufferCount)
        {
            if (buffer.Length >= BufferLength)
            {
                // A large read goes straight through; the buffer is for the small ones.
                byte[] direct = new byte[buffer.Length];
                int read = ReadAt(_position, direct);
                direct.AsSpan(0, read).CopyTo(buffer);
                _position += read;
                return read;
            }

            _bufferStart = _position;
            _bufferCount = ReadAt(_position, _buffer);
            if (_bufferCount == 0)
            {
                return 0;
            }
        }

        int at = (int)(_position - _bufferStart);
        int count = Math.Min(buffer.Length, _bufferCount - at);
        _buffer.AsSpan(at, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override int ReadByte()
    {
        Span<byte> one = stackalloc byte[1];
        return Read(one) == 1 ? one[0] : -1;
    }

    /// <summary>Synchronous underneath: this stream only ever runs on the worker's thread.</summary>
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Read(buffer.Span));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.FromResult(Read(buffer.AsSpan(offset, count)));

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => Current.Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, null),
        };
        return _position;
    }

    /// <summary>Forgets what is buffered: the archive behind the next handle may have changed.</summary>
    public void Forget() => _bufferCount = 0;

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int ReadAt(long offset, byte[] destination)
    {
        int total = 0;
        while (total < destination.Length)
        {
            ValueTask<ReadResult> pending = Current.ReadAtAsync(offset + total, destination.AsMemory(total), Token);
            ReadResult read = pending.IsCompletedSuccessfully ? pending.Result : pending.AsTask().GetAwaiter().GetResult();
            if (read.Value is not BytesRead bytes)
            {
                throw new SourceFailedException(read);
            }

            if (bytes.Count == 0)
            {
                break;
            }

            total += bytes.Count;
        }

        return total;
    }
}
