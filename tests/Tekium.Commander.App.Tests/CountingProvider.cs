using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Watching;

namespace Tekium.Commander.App.Tests;

/// <summary>A watchable provider passed through, counting listings (docs/adr/0054): how often a panel reads its folder.</summary>
internal sealed class CountingProvider(IWatchableFileSystemProvider inner) : IWatchableFileSystemProvider
{
    private int _listings;

    public int Listings => Volatile.Read(ref _listings);

    public string Scheme => inner.Scheme;

    public FileSystemCapabilities Capabilities => inner.Capabilities;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _listings);
        return inner.ListAsync(path, cancellationToken);
    }

    public ValueTask<ListResult> ListNamesAsync(VfsPath path, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _listings);
        return inner.ListNamesAsync(path, cancellationToken);
    }

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) => inner.StatAsync(path, cancellationToken);

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => inner.OpenReadAsync(path, cancellationToken);

    public WatchResult Watch(VfsPath directory, Action changed) => inner.Watch(directory, changed);
}
