using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Compressed;

/// <summary>
/// One decompressor of a compressed tar, reading forward from the start of the archive (docs/adr/0042 §4, 0043 §4).
/// What it read is never an exception: a damaged stream, a failed read and a cancellation come back as results.
/// </summary>
internal interface IDecoder : IAsyncDisposable
{
    /// <summary>The next decompressed bytes.</summary>
    /// <param name="archive">The compressed archive, as opened by whoever reads now.</param>
    /// <param name="path">What a damaged archive is reported against.</param>
    /// <param name="buffer">Where to put the bytes.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Bytes read, 0 at the end, once every check the format has (CRC, length) has passed.</returns>
    ValueTask<ReadResult> ReadAsync(IRandomAccessReadHandle archive, VfsPath path, Memory<byte> buffer, CancellationToken cancellationToken);
}
