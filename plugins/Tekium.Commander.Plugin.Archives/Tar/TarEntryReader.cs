using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>
/// Reads one entry's content: a contiguous range of the archive. Owns the archive handle for this open only
/// (docs/adr/0016). Tar keeps no checksum of content, so only an archive that ends early is detected.
/// </summary>
internal sealed class TarEntryReader(IRandomAccessReadHandle archive, VfsPath path, long start, long size) : IReadHandle
{
    private long _read;

    public async ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        long remaining = size - _read;
        if (remaining <= 0 || buffer.Length == 0)
        {
            return new BytesRead(0);
        }

        ReadResult read = await archive.ReadAtAsync(start + _read, buffer[..(int)Math.Min(buffer.Length, remaining)], cancellationToken).ConfigureAwait(false);
        if (read.Value is BytesRead { Count: 0 })
        {
            return new Unreadable(path, UnreadableReason.Damaged);   // the archive ends inside the entry
        }

        if (read.Value is BytesRead bytes)
        {
            _read += bytes.Count;
        }

        return read;
    }

    public ValueTask DisposeAsync() => archive.DisposeAsync();
}
