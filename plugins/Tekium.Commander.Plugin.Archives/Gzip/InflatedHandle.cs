using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Gzip;

/// <summary>
/// The inflated content of a gzip file, readable at any offset (docs/adr/0042 §4): the tar reader works over it as over
/// a plain tar. Its <see cref="Length"/> is unknown, <see cref="long.MaxValue"/>, until the end has been read; then exact.
/// The inflater goes back to <paramref name="cache"/> when done, unless it broke or ended.
/// </summary>
/// <param name="archive">The compressed archive.</param>
/// <param name="ownsArchive">Whether disposing this disposes <paramref name="archive"/>: an entry's reader owns it, indexing does not.</param>
/// <param name="path">What a damaged archive is reported against.</param>
/// <param name="cache">Where inflaters are taken from and kept; null to keep none (indexing reads to the end).</param>
/// <param name="index">The archive's index, the key in <paramref name="cache"/>.</param>
/// <param name="inflated">Told how many bytes each inflation produced.</param>
internal sealed class InflatedHandle(IRandomAccessReadHandle archive, bool ownsArchive, VfsPath path, InflaterCache? cache, object? index, Action<long> inflated) : IRandomAccessReadHandle
{
    private Inflater? _inflater;
    private long _sequential;

    public long Length => _inflater is { Ended: true } ended ? ended.Position : long.MaxValue;

    public async ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_inflater is null || !_inflater.Reaches(offset))
        {
            if (_inflater is not null)
            {
                await _inflater.DisposeAsync().ConfigureAwait(false);
            }

            _inflater = (index is null ? null : cache?.Take(index, offset)) ?? new Inflater(inflated);
        }

        return await _inflater.ReadAtAsync(archive, path, offset, buffer, cancellationToken).ConfigureAwait(false);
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
    /// Inflates to the end, so every member's CRC and length are checked: a tar's end marker comes before the gzip
    /// trailer, and a damaged archive must not index as sound.
    /// </summary>
    /// <returns>Bytes read 0 at the end; or why the end was not reached.</returns>
    public async ValueTask<ReadResult> DrainAsync(CancellationToken cancellationToken)
    {
        byte[] scratch = new byte[64 * 1024];
        long at = _inflater?.Position ?? 0;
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

        if (_inflater is not { } inflater)
        {
            return;
        }

        _inflater = null;
        Inflater? released = inflater.Broken || inflater.Ended || cache is null || index is null ? inflater : cache.Keep(index, inflater);
        if (released is not null)
        {
            await released.DisposeAsync().ConfigureAwait(false);
        }
    }
}
