namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>
/// Reads a part of the package up to a limit, and ends there: a zip entry may inflate far beyond what it declares. The
/// XML reader then meets a document cut short and reports it as damaged.
/// </summary>
/// <param name="inner">The entry's stream; disposed with this one.</param>
/// <param name="limit">How many bytes at most.</param>
internal sealed class CappedReadStream(Stream inner, long limit) : Stream
{
    private long _read;

    /// <summary>Whether the part held more than the limit.</summary>
    public bool Exceeded { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (_read >= limit)
        {
            // One byte more tells a part exactly at the limit from one past it.
            Span<byte> probe = stackalloc byte[1];
            Exceeded |= inner.Read(probe) > 0;
            return 0;
        }

        int count = inner.Read(buffer[..(int)Math.Min(buffer.Length, limit - _read)]);
        _read += count;
        return count;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
