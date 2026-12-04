using System.IO.Compression;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Gzip;

/// <summary>
/// A gzip stream inflated forward from its start, at <see cref="Position"/> (docs/adr/0042 §4). A read ahead of it
/// inflates up to there; a read a little behind comes from <see cref="LookBack"/>; further behind needs a new
/// inflater. Kept between opens of the same archive, so unpacking every entry in order inflates it once.
/// </summary>
internal sealed class Inflater : IAsyncDisposable
{
    /// <summary>Twice the tar index's window: what it may step back over.</summary>
    private const int LookBackLength = 128 * 1024;

    private readonly SourceStream _source = new();
    private readonly GZipStream _gzip;
    private readonly LookBack _recent = new(LookBackLength);
    private readonly Action<long> _inflated;
    private byte[]? _skip;

    /// <param name="inflated">Told how many bytes each inflation produced: what tests count.</param>
    public Inflater(Action<long> inflated)
    {
        _inflated = inflated;
        _gzip = new GZipStream(_source, CompressionMode.Decompress, leaveOpen: true);
    }

    /// <summary>Offset, in the inflated stream, of the next byte it produces.</summary>
    public long Position { get; private set; }

    /// <summary>Whether it reached the end, having checked every member's CRC and length.</summary>
    public bool Ended { get; private set; }

    /// <summary>Whether a read failed: its state can no longer be trusted, so it is not kept.</summary>
    public bool Broken { get; private set; }

    /// <summary>Whether a read at <paramref name="offset"/> can start here, without inflating from the start.</summary>
    public bool Reaches(long offset) => !Broken && (offset >= Position || Covers(offset));

    /// <summary>
    /// Reads from <paramref name="offset"/>, which it <see cref="Reaches"/>, through <paramref name="handle"/>: the archive
    /// as opened by whoever asks now.
    /// </summary>
    /// <param name="handle">The compressed archive.</param>
    /// <param name="path">What a damaged archive is reported against.</param>
    /// <param name="offset">Where to read, in the inflated stream.</param>
    /// <param name="buffer">Where to put the bytes.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Bytes read, 0 at the end; or the failure, after which this inflater is <see cref="Broken"/>.</returns>
    public async ValueTask<ReadResult> ReadAtAsync(IRandomAccessReadHandle handle, VfsPath path, long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (offset < Position)
        {
            int kept = _recent.CopyFrom(offset, buffer.Span);
            return kept > 0 ? new BytesRead(kept) : throw new InvalidOperationException("Read behind what this inflater keeps.");
        }

        _source.Handle = handle;
        try
        {
            while (Position < offset)
            {
                _skip ??= new byte[64 * 1024];
                int skipped = await InflateAsync(_skip.AsMemory(0, (int)Math.Min(_skip.Length, offset - Position)), cancellationToken).ConfigureAwait(false);
                if (skipped == 0)
                {
                    return new BytesRead(0);   // the stream ends before the offset
                }
            }

            return new BytesRead(await InflateAsync(buffer, cancellationToken).ConfigureAwait(false));
        }
        catch (SourceFailedException failure)
        {
            Broken = true;
            return failure.Result;
        }
        catch (InvalidDataException)
        {
            // Not gzip, a bad deflate block, or a CRC or length that does not match: the archive is damaged.
            Broken = true;
            return new Unreadable(path, UnreadableReason.Damaged);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Broken = true;
            return new Cancelled();
        }
        finally
        {
            _source.Handle = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gzip.DisposeAsync().ConfigureAwait(false);
        await _source.DisposeAsync().ConfigureAwait(false);
    }

    private bool Covers(long offset)
    {
        Span<byte> probe = stackalloc byte[1];
        return _recent.CopyFrom(offset, probe) == 1;
    }

    private async ValueTask<int> InflateAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (buffer.Length == 0)
        {
            return 0;
        }

        int read = await _gzip.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read == 0)
        {
            Ended = true;   // GZipStream has checked the trailer of every member
            return 0;
        }

        _recent.Append(buffer.Span[..read]);
        Position += read;
        _inflated(read);
        return read;
    }
}
