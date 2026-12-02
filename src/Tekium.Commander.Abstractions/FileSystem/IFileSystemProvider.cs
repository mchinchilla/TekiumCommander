using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.FileSystem;

/// <summary>
/// The central port (PLAN.md §2). A panel never knows whether it shows a local disk, an archive or a remote host.
/// Grows with the milestones: copy and open-read arrive in M3.
/// </summary>
public interface IFileSystemProvider
{
    /// <summary>Scheme this provider serves. Never translated.</summary>
    string Scheme { get; }

    /// <summary>Optional operations this provider supports.</summary>
    FileSystemCapabilities Capabilities { get; }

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
}
