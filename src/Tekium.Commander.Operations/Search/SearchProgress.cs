using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations.Search;

/// <summary>
/// How far a search has gone (docs/adr/0059): written by its threads, read by the UI whenever it likes. Counts are
/// exact once the search ends; the folder is the last one entered by any thread.
/// </summary>
internal sealed class SearchProgress
{
    private long _folders;
    private long _files;
    private long _unread;
    private VfsPath _current;
    private readonly Lock _gate = new();

    /// <summary>Folders listed.</summary>
    public long Folders => Interlocked.Read(ref _folders);

    /// <summary>Files and links looked at by name.</summary>
    public long Files => Interlocked.Read(ref _files);

    /// <summary>Folders that could not be listed and files whose text could not be read.</summary>
    public long Unread => Interlocked.Read(ref _unread);

    public VfsPath Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    internal void Entered(VfsPath folder)
    {
        Interlocked.Increment(ref _folders);
        lock (_gate)
        {
            _current = folder;
        }
    }

    internal void Looked(int files) => Interlocked.Add(ref _files, files);

    internal void Missed() => Interlocked.Increment(ref _unread);
}
