using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// A compressed tar decoded forward from its start, at <see cref="Position"/> (docs/adr/0042 §4). A read ahead of it
/// decodes up to there; a read a little behind comes from <see cref="LookBack"/>; further behind needs a new cursor.
/// Kept between opens of the same archive, so unpacking every entry in order decodes it once.
/// </summary>
/// <param name="decoder">The decompressor, owned from here.</param>
/// <param name="decoded">Told how many bytes each read produced: what tests count.</param>
internal sealed class DecodeCursor(IDecoder decoder, Action<long> decoded) : IAsyncDisposable
{
    /// <summary>Twice the tar index's window: what it may step back over.</summary>
    private const int LookBackLength = 128 * 1024;

    private readonly LookBack _recent = new(LookBackLength);
    private byte[]? _skip;

    /// <summary>Offset, in the decoded stream, of the next byte it produces.</summary>
    public long Position { get; private set; }

    /// <summary>Whether it reached the end, having passed every check the format has.</summary>
    public bool Ended { get; private set; }

    /// <summary>Whether a read failed: its state can no longer be trusted, so it is not kept.</summary>
    public bool Broken { get; private set; }

    /// <summary>Whether a read at <paramref name="offset"/> can start here, without decoding from the start.</summary>
    public bool Reaches(long offset) => !Broken && (offset >= Position || Covers(offset));

    /// <summary>
    /// Reads from <paramref name="offset"/>, which it <see cref="Reaches"/>, through <paramref name="handle"/>: the archive
    /// as opened by whoever asks now.
    /// </summary>
    /// <returns>Bytes read, 0 at the end; or the failure, after which this cursor is <see cref="Broken"/>.</returns>
    public async ValueTask<ReadResult> ReadAtAsync(IRandomAccessReadHandle handle, VfsPath path, long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (offset < Position)
        {
            int kept = _recent.CopyFrom(offset, buffer.Span);
            return kept > 0 ? new BytesRead(kept) : throw new InvalidOperationException("Read behind what this cursor keeps.");
        }

        while (Position < offset)
        {
            _skip ??= new byte[64 * 1024];
            ReadResult skipped = await DecodeAsync(handle, path, _skip.AsMemory(0, (int)Math.Min(_skip.Length, offset - Position)), cancellationToken).ConfigureAwait(false);
            if (skipped.Value is not BytesRead { Count: > 0 })
            {
                return skipped;   // the stream ends before the offset, or failed
            }
        }

        return await DecodeAsync(handle, path, buffer, cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => decoder.DisposeAsync();

    private bool Covers(long offset)
    {
        Span<byte> probe = stackalloc byte[1];
        return _recent.CopyFrom(offset, probe) == 1;
    }

    private async ValueTask<ReadResult> DecodeAsync(IRandomAccessReadHandle handle, VfsPath path, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (buffer.Length == 0)
        {
            return new BytesRead(0);
        }

        ReadResult read = await decoder.ReadAsync(handle, path, buffer, cancellationToken).ConfigureAwait(false);
        if (read.Value is not BytesRead bytes)
        {
            Broken = true;
            return read;
        }

        if (bytes.Count == 0)
        {
            Ended = true;   // the decoder has checked the format's trailer
            return read;
        }

        _recent.Append(buffer.Span[..bytes.Count]);
        Position += bytes.Count;
        decoded(bytes.Count);
        return read;
    }
}
