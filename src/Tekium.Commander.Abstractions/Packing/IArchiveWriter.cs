using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Abstractions.Packing;

/// <summary>
/// One archive being written, entry by entry, in the order the caller walks (docs/adr/0042). After any result but
/// <see cref="Packed"/> the archive is incomplete: the caller stops and deletes it. Disposing releases what it holds and
/// writes nothing more.
/// </summary>
public interface IArchiveWriter : IAsyncDisposable
{
    /// <summary>Adds a folder, so an empty one is kept too.</summary>
    /// <param name="entry">Its name inside the archive.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The outcome.</returns>
    ValueTask<PackResult> AddDirectoryAsync(PackEntry entry, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a file, reading <paramref name="content"/> to its end. It must hold <see cref="PackEntry.Size"/> bytes, no more
    /// and no fewer: some formats write the size before the data.
    /// </summary>
    /// <param name="entry">Its name, size and metadata.</param>
    /// <param name="content">The file, read from its start; the caller disposes it.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The outcome.</returns>
    ValueTask<PackResult> AddFileAsync(PackEntry entry, IReadHandle content, CancellationToken cancellationToken);

    /// <summary>Writes what ends the archive (a directory, a trailer). Nothing is added after it.</summary>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The outcome.</returns>
    ValueTask<PackResult> FinishAsync(CancellationToken cancellationToken);
}
