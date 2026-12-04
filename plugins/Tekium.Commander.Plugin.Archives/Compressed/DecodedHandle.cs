using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// The decoded content of a compressed tar, readable at any offset (docs/adr/0042 §4): the tar reader works over it as
/// over a plain tar. Its <see cref="Length"/> is unknown, <see cref="long.MaxValue"/>, until the end has been read;
/// then exact. The cursor goes back to <paramref name="cache"/> when done, unless it broke or ended.
/// </summary>
/// <param name="archive">The compressed archive.</param>
/// <param name="ownsArchive">Whether disposing this disposes <paramref name="archive"/>: an entry's reader owns it, indexing does not.</param>
/// <param name="path">What a damaged archive is reported against.</param>
/// <param name="cache">Where cursors are taken from and kept; null to keep none (indexing reads to the end).</param>
/// <param name="index">The archive's index, the key in <paramref name="cache"/>.</param>
/// <param name="newCursor">Makes a cursor at the start of the archive.</param>
internal sealed class DecodedHandle(IRandomAccessReadHandle archive, bool ownsArchive, VfsPath path, IdleCache<DecodeCursor>? cache, object? index, Func<DecodeCursor> newCursor) : IRandomAccessReadHandle
{
    private DecodeCursor? _cursor;
    private long _sequential;

    public long Length => _cursor is { Ended: true } ended ? ended.Position : long.MaxValue;

    public async ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_cursor is null || !_cursor.Reaches(offset))
        {
            if (_cursor is not null)
            {
                await _cursor.DisposeAsync().ConfigureAwait(false);
            }

            // The furthest along that reaches the offset: the least to decode.
            _cursor = (index is null ? null : cache?.Take(index, cursor => cursor.Reaches(offset) ? cursor.Position : -1)) ?? newCursor();
        }

        return await _cursor.ReadAtAsync(archive, path, offset, buffer, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        ReadResult read = await ReadAtAsync(_sequential, buffer, cancellationToken).ConfigureAwait(false);
        if (read.Value is BytesRead bytes)
        {
            _sequential += bytes.Count;
        }

        return read;
    }

    /// <summary>
    /// Decodes to the end, so every check the format has runs: a tar's end marker comes before the compressed stream's
    /// trailer, and a damaged archive must not index as sound.
    /// </summary>
    /// <returns>Bytes read 0 at the end; or why the end was not reached.</returns>
    public async ValueTask<ReadResult> DrainAsync(CancellationToken cancellationToken)
    {
        byte[] scratch = new byte[64 * 1024];
        long at = _cursor?.Position ?? 0;
        while (true)
        {
            ReadResult read = await ReadAtAsync(at, scratch, cancellationToken).ConfigureAwait(false);
            if (read.Value is not BytesRead { Count: > 0 } bytes)
            {
                return read;
            }

            at += bytes.Count;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (ownsArchive)
        {
            await archive.DisposeAsync().ConfigureAwait(false);
        }

        if (_cursor is not { } cursor)
        {
            return;
        }

        _cursor = null;
        if (cursor.Broken || cursor.Ended || cache is null || index is null)
        {
            await cursor.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            await cache.KeepAsync(index, cursor).ConfigureAwait(false);
        }
    }
}
