using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem.Reading;

namespace Tekium.Commander.FileSystem;

/// <summary>The <c>file</c> scheme. Copy, write and rename arrive in M3; until then it advertises no capabilities.</summary>
internal sealed class LocalFileSystemProvider(IDirectoryReader reader, IDirectoryReader? names = null) : IFileSystemProvider
{
    public string Scheme => VfsPath.LocalScheme;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) => ReadAsync(reader, path, cancellationToken);

    public ValueTask<ListResult> ListNamesAsync(VfsPath path, CancellationToken cancellationToken) =>
        ReadAsync(names ?? reader, path, cancellationToken);

    private static async ValueTask<ListResult> ReadAsync(IDirectoryReader reader, VfsPath path, CancellationToken cancellationToken)
    {
        if (!string.Equals(path.Scheme, VfsPath.LocalScheme, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Scheme '{path.Scheme}' is not served by the local provider.", nameof(path));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        // Directory reads are blocking syscalls: run them off the caller's thread, once per listing.
        return await Task.Run(() => reader.Read(path, cancellationToken), CancellationToken.None).ConfigureAwait(false);
    }
}
