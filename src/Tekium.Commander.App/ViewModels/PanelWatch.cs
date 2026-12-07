using System.Diagnostics;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Watching;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// The OS watch on the folder a panel shows (docs/adr/0054). Started on the pool, before the listing it follows is
/// read, so no change can fall between the two. Notices arrive on any thread: they are counted, and the first one is
/// posted once to the UI thread. The panel then waits for the burst to end and lists again, with a new watch.
/// </summary>
internal sealed class PanelWatch : IDisposable
{
    private IDisposable? _handle;
    private int _changes;
    private int _signalled;
    private SynchronizationContext? _context;
    private Action<PanelWatch>? _signal;

    private PanelWatch(VfsPath path) => Path = path;

    /// <summary>The folder watched.</summary>
    public VfsPath Path { get; }

    /// <summary>Notices so far: the panel compares two reads to tell whether the burst has ended.</summary>
    public int Changes => Volatile.Read(ref _changes);

    /// <summary>A pause for the burst to end is under way (UI thread only).</summary>
    public bool Following { get; set; }

    /// <summary>Watches <paramref name="path"/> if its provider can; null otherwise. On the pool: it may block briefly.</summary>
    public static PanelWatch? Start(IFileSystemProvider provider, VfsPath path)
    {
        if (provider is not IWatchableFileSystemProvider watchable)
        {
            return null;
        }

        PanelWatch? watch = new PanelWatch(path);
        try
        {
            WatchResult result = watchable.Watch(path, watch.OnChanged);
            watch._handle = result switch
            {
                DirectoryWatched watched => watched.Watch,
                NotFound or Denied or Failed => null,
            };

            if (watch._handle is null)
            {
                Trace.TraceWarning("panel: not watching {0}: {1}", path, result.Value);
                return null;
            }

            PanelWatch started = watch;
            watch = null;
            return started;
        }
        finally
        {
            watch?.Dispose();
        }
    }

    /// <summary>
    /// The panel adopts it (UI thread): from now on the first notice is posted to <paramref name="context"/>. Notices that
    /// came before, while the listing was read, are posted now: the listing may predate them.
    /// </summary>
    public void Attach(SynchronizationContext context, Action<PanelWatch> signal)
    {
        _signal = signal;

        // A full fence between publishing the context and reading the flag: OnChanged does the reverse (flag, then
        // context), and without one both sides could miss each other, leaving the flag set and nothing ever posted.
        Interlocked.Exchange(ref _context, context);
        if (Volatile.Read(ref _signalled) == 1)
        {
            Post(context);
        }
    }

    public void Dispose()
    {
        Volatile.Write(ref _context, null);
        _handle?.Dispose();
    }

    private void OnChanged()
    {
        Interlocked.Increment(ref _changes);
        if (Interlocked.Exchange(ref _signalled, 1) == 0 && Volatile.Read(ref _context) is { } context)
        {
            Post(context);
        }
    }

    /// <summary>Posting twice (a notice racing <see cref="Attach"/>) is harmless: the panel ignores a second signal while following.</summary>
    private void Post(SynchronizationContext context) =>
        context.Post(static state => ((PanelWatch)state!).Deliver(), this);

    private void Deliver()
    {
        if (Volatile.Read(ref _context) is not null)
        {
            _signal?.Invoke(this);
        }
    }
}
