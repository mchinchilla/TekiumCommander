using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.FileSystem;

/// <summary>
/// The central port (PLAN.md §2). A panel never knows whether it shows a local disk, an archive or a remote host.
/// Grows with the milestones. Writes are a separate, optional interface: <see cref="IWritableFileSystemProvider"/>.
/// </summary>
public interface IFileSystemProvider
{
    /// <summary>Scheme this provider serves. Never translated.</summary>
    string Scheme { get; }

    /// <summary>Optional operations this provider supports.</summary>
    FileSystemCapabilities Capabilities { get; }

    /// <summary>
    /// How many files a copy or move may transfer through this provider at once (docs/adr/0024). More than 1 is a
    /// promise: every call is safe while others run, from any thread. The engine adds its own walk (a folder's mkdir,
    /// its listing) alongside. The default, 1, is one call at a time (contract 0.7, additive).
    /// </summary>
    int MaxConcurrentTransfers => 1;

    /// <summary>
    /// Whether each call pays latency, as over a network, so overlapping them shortens the whole. Files go several at
    /// once only when an end gains from it, within what both tolerate (contract 0.7, additive).
    /// </summary>
    bool GainsFromConcurrentTransfers => false;

    /// <summary>Lists the direct children of a directory.</summary>
    /// <param name="path">Directory to list.</param>
    /// <param name="cancellationToken">Cancels the listing; the result is then <see cref="Cancelled"/>.</param>
    /// <returns>
    /// The outcome. On <see cref="Listed"/> and <see cref="Incomplete"/> the caller owns the
    /// <see cref="DirectoryListing"/> and must dispose it.
    /// </returns>
    ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken);

    /// <summary>
    /// Lists names and directory-ness, as fast as the provider can, for a first look at a large directory. Entries
    /// may carry <see cref="FileEntryAttributes.MetadataPending"/> (then <see cref="DirectoryListing.HasPendingMetadata"/>
    /// is set) and the caller follows with <see cref="ListAsync"/>. The default is the full listing, so a provider
    /// without a cheaper path implements nothing (contract 0.2, additive).
    /// </summary>
    /// <param name="path">Directory to list.</param>
    /// <param name="cancellationToken">Cancels the listing; the result is then <see cref="Cancelled"/>.</param>
    /// <returns>Same ownership rules as <see cref="ListAsync"/>.</returns>
    ValueTask<ListResult> ListNamesAsync(VfsPath path, CancellationToken cancellationToken) => ListAsync(path, cancellationToken);

    /// <summary>Describes one entry, links not followed.</summary>
    /// <param name="path">Entry to describe.</param>
    /// <param name="cancellationToken">Cancels the call; the result is then <see cref="Cancelled"/>.</param>
    /// <returns>The outcome.</returns>
    ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken);

    /// <summary>Opens a file to read its content sequentially. Every provider can: it is how a copy leaves it.</summary>
    /// <param name="path">File to open.</param>
    /// <param name="cancellationToken">Cancels the call; the result is then <see cref="Cancelled"/>.</param>
    /// <returns>On <see cref="Opened"/> the caller owns the handle and disposes it.</returns>
    ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken);
}
