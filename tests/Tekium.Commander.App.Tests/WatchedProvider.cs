using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Watching;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// A scripted provider that can watch (docs/adr/0054): listings come from <see cref="Listings"/>, and the test plays the
/// OS by calling <see cref="Change"/>. Watches start from the pool, so the list is locked.
/// </summary>
internal sealed class WatchedProvider : IWatchableFileSystemProvider
{
    private readonly List<Subscription> _watches = [];

    public ScriptedProvider Listings { get; } = new();

    public string Scheme => Listings.Scheme;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>What <see cref="Watch(VfsPath, Action)"/> answers next when not watching; null watches.</summary>
    public WatchResult? Refuse { get; set; }

    /// <summary>Paths watched and not disposed.</summary>
    public IReadOnlyList<VfsPath> Watched()
    {
        lock (_watches)
        {
            return _watches.Where(watch => !watch.Disposed).Select(watch => watch.Path).ToArray();
        }
    }

    /// <summary>Every watch started so far, disposed or not.</summary>
    public int Started
    {
        get
        {
            lock (_watches)
            {
                return _watches.Count;
            }
        }
    }

    /// <summary>Plays the OS: something changed in <paramref name="path"/>, <paramref name="times"/> notices.</summary>
    public void Change(VfsPath path, int times = 1)
    {
        Subscription[] live;
        lock (_watches)
        {
            live = _watches.Where(watch => !watch.Disposed && watch.Path == path).ToArray();
        }

        foreach (Subscription watch in live)
        {
            for (int i = 0; i < times; i++)
            {
                watch.Changed();
            }
        }
    }

    public WatchResult Watch(VfsPath directory, Action changed)
    {
        if (Refuse is { } refused)
        {
            return refused;
        }

        var watch = new Subscription(directory, changed);
        lock (_watches)
        {
            _watches.Add(watch);
        }

        return new DirectoryWatched(watch);
    }

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) => Listings.ListAsync(path, cancellationToken);

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) => Listings.StatAsync(path, cancellationToken);

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => Listings.OpenReadAsync(path, cancellationToken);

    private sealed class Subscription(VfsPath path, Action changed) : IDisposable
    {
        public VfsPath Path => path;

        public Action Changed => changed;

        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
