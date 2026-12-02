namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// A read handle that can also read at any offset, for formats that index their content (a zip's central directory is
/// at the end). Optional: test for it on <see cref="Opened.Handle"/> (docs/adr/0016).
/// </summary>
public interface IRandomAccessReadHandle : IReadHandle
{
    /// <summary>The file's length when it was opened.</summary>
    long Length { get; }

    /// <summary>
    /// Reads at <paramref name="offset"/> without moving the sequential position. Stateless, so several readers may
    /// share one handle from different threads.
    /// </summary>
    /// <param name="offset">Where to start, from the beginning of the file.</param>
    /// <param name="buffer">Where to put the bytes.</param>
    /// <param name="cancellationToken">Cancels the read; the result is then <see cref="Listing.Cancelled"/>.</param>
    /// <returns><see cref="BytesRead"/>, fewer than asked only at end of file.</returns>
    ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken);
}
