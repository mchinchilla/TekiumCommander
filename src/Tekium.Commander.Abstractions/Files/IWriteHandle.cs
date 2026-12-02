namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Sequential writer over a file being created, from <see cref="FileSystem.IWritableFileSystemProvider.CreateFileAsync"/>.
/// Disposing without <see cref="CommitAsync"/> abandons it: the partial file stays, and the caller deletes it.
/// </summary>
public interface IWriteHandle : IAsyncDisposable
{
    /// <summary>Appends the whole buffer.</summary>
    /// <param name="buffer">Bytes to write.</param>
    /// <param name="cancellationToken">Cancels the write; the result is then <see cref="Listing.Cancelled"/>.</param>
    /// <returns>The outcome.</returns>
    ValueTask<WriteResult> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);

    /// <summary>
    /// Completes the file: flushes it and applies what the provider supports of <paramref name="source"/>'s metadata
    /// (last write time, permission bits). Does not force the data to stable storage.
    /// </summary>
    /// <param name="source">The entry the content came from.</param>
    /// <param name="cancellationToken">Cancels the commit.</param>
    /// <returns>The outcome. Write errors the OS delayed surface here.</returns>
    ValueTask<CommitResult> CommitAsync(EntrySnapshot source, CancellationToken cancellationToken);
}
