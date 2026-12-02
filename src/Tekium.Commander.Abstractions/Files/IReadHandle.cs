namespace Tekium.Commander.Abstractions.Files;

/// <summary>Sequential reader over one file's content, from <see cref="FileSystem.IFileSystemProvider.OpenReadAsync"/>.</summary>
public interface IReadHandle : IAsyncDisposable
{
    /// <summary>Reads the next bytes into the start of <paramref name="buffer"/>.</summary>
    /// <param name="buffer">Where to put them.</param>
    /// <param name="cancellationToken">Cancels the read; the result is then <see cref="Listing.Cancelled"/>.</param>
    /// <returns><see cref="BytesRead"/> with zero at end of file.</returns>
    ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
}
