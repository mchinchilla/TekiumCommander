using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Plugin.Archives.Blocking;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>
/// The compression library's view of one archive, with the thread it runs on (docs/adr/0043 §2, §5): the archive opened,
/// and where its decoder stands. Kept idle between opens of the same archive, so reading entries in archive order
/// continues where the last one stopped instead of decoding a solid block from its start each time. Every member but
/// <see cref="Rank"/> and <see cref="Broken"/> runs on the session's thread, through <see cref="RunAsync"/>.
/// </summary>
internal abstract class LibrarySession : IAsyncDisposable
{
    private readonly BlockingWorker _worker = new();

    /// <summary>A call into the library failed: its state can no longer be trusted, so it is not kept.</summary>
    public bool Broken { get; set; }

    /// <summary>The archive as the library reads it.</summary>
    protected BlockingSource Source { get; } = new();

    /// <summary>Runs <paramref name="work"/> on the session's thread, reading through <paramref name="archive"/>.</summary>
    public Task<T> RunAsync<T>(IRandomAccessReadHandle archive, Func<T> work, CancellationToken cancellationToken) =>
        _worker.RunAsync(() =>
        {
            Source.Handle = archive;
            Source.Token = cancellationToken;
            try
            {
                return work();
            }
            finally
            {
                Source.Handle = null;
                Source.Token = default;
            }
        });

    /// <summary>Opens the archive and lists its entries, in the library's order.</summary>
    public abstract List<LibraryEntry> List();

    /// <summary>The content of entry <paramref name="ordinal"/>, which has some; the session keeps the stream.</summary>
    public abstract Stream Open(int ordinal);

    /// <summary>Entry <paramref name="ordinal"/> was read to its end and matched its CRC.</summary>
    public abstract void Finished(int ordinal);

    /// <summary>The entry opened last was not read to its end.</summary>
    public abstract void Abandon();

    /// <summary>How cheaply this session gets to entry <paramref name="ordinal"/>: higher is cheaper. Any thread, while idle.</summary>
    public abstract long Rank(int ordinal);

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The library may throw while closing a damaged archive; there is nothing left to report, only the thread to end.")]
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _worker.RunAsync(() =>
            {
                Close();
                return 0;
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Closing what is being let go: the archive was already reported as it was found.
        }

        await _worker.DisposeAsync().ConfigureAwait(false);
        await Source.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Disposes what the library holds.</summary>
    protected abstract void Close();
}
