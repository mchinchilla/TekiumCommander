using System.IO.Compression;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>gzip, with the standard library's decoder: asynchronous all the way, so no thread of its own (docs/adr/0042 §4).</summary>
internal sealed class GzipDecoder : IDecoder
{
    private readonly SourceStream _source = new();
    private readonly GZipStream _gzip;

    public GzipDecoder() => _gzip = new GZipStream(_source, CompressionMode.Decompress, leaveOpen: true);

    public async ValueTask<ReadResult> ReadAsync(IRandomAccessReadHandle archive, VfsPath path, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        _source.Handle = archive;
        try
        {
            return new BytesRead(await _gzip.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));
        }
        catch (SourceFailedException failure)
        {
            return failure.Result;
        }
        catch (InvalidDataException)
        {
            // Not gzip, a bad deflate block, or a CRC or length that does not match: GZipStream's only way to say so.
            return new Unreadable(path, UnreadableReason.Damaged);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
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
}
