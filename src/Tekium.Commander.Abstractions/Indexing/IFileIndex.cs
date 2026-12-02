namespace Tekium.Commander.Abstractions.Indexing;

/// <summary>
/// Port for indexed search. Declared only; no implementation until M7 (PLAN.md §2, D12).
/// Until then search walks the tree directly.
/// </summary>
public interface IFileIndex
{
    /// <summary>Whether the index can answer, and how fresh it is.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The current state.</returns>
    ValueTask<IndexState> StateAsync(CancellationToken cancellationToken);

    /// <summary>Paths matching <paramref name="query"/>.</summary>
    /// <param name="query">Substring or glob.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Matches, streamed.</returns>
    IAsyncEnumerable<VfsPath> SearchAsync(IndexQuery query, CancellationToken cancellationToken);

    /// <summary>Applies file system changes reported by the OS watcher.</summary>
    /// <param name="changes">Batch of changes.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Completion.</returns>
    ValueTask ApplyAsync(ReadOnlyMemory<FsChange> changes, CancellationToken cancellationToken);
}
