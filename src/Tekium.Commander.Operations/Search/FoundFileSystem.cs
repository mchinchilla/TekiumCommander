using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Operations.Search;

/// <summary>
/// Found files as folders (docs/adr/0060): "found:///3" lists what the third fed search found, wherever each entry
/// lives. It only lists: nothing is read, written or watched through it, and operations get each entry's own path from
/// <see cref="TryResolve"/>. Every listing asks each entry's provider about it again, so what was deleted or moved
/// since is gone from the list; nothing found is kept on disk.
/// </summary>
internal sealed class FoundFileSystem(IFileSystemLookup lookup) : IFileSystemProvider
{
    public const string SchemeName = "found";

    /// <summary>Lists kept: an older one lists as not found, like a folder deleted since.</summary>
    public const int Kept = 16;

    private readonly Lock _gate = new();
    private readonly Dictionary<int, FoundList> _lists = [];
    private int _last;

    public string Scheme => SchemeName;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>Keeps <paramref name="list"/> and returns the folder that lists it.</summary>
    public VfsPath Add(FoundList list)
    {
        lock (_gate)
        {
            int id = ++_last;
            _lists[id] = list;
            _lists.Remove(id - Kept);
            return new VfsPath(SchemeName, string.Concat("/", id.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>The list <paramref name="folder"/> shows, while it is kept.</summary>
    public bool TryGet(VfsPath folder, [NotNullWhen(true)] out FoundList? list)
    {
        list = null;
        if (folder.Scheme != SchemeName || folder.Container is not null || folder.Path.Length < 2
            || !int.TryParse(folder.Path.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
        {
            return false;
        }

        lock (_gate)
        {
            return _lists.TryGetValue(id, out list);
        }
    }

    /// <summary>Where the entry <paramref name="folder"/> lists as <paramref name="name"/> really is.</summary>
    public bool TryResolve(VfsPath folder, string name, [NotNullWhen(true)] out VfsPath? path)
    {
        path = null;
        return TryGet(folder, out FoundList? list) && list.TryResolve(name, out path);
    }

    public async ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (!TryGet(path, out FoundList? list))
        {
            return new NotFound(path);
        }

        IReadOnlyList<VfsPath> items = list.Items;
        var seen = new EntrySnapshot?[items.Count];
        int width = items.Count > 0 && lookup.TryGet(items[0].Scheme, out IFileSystemProvider? first) ? FileSearch.WidthFor(first) : 1;
        int next = -1;
        var workers = new Task[Math.Min(width, Math.Max(items.Count, 1))];
        for (int w = 0; w < workers.Length; w++)
        {
            workers[w] = Task.Run(
                async () =>
                {
                    for (int i = Interlocked.Increment(ref next); i < items.Count && !cancellationToken.IsCancellationRequested; i = Interlocked.Increment(ref next))
                    {
                        VfsPath item = items[i];
                        if (lookup.TryGet(item.Scheme, out IFileSystemProvider? provider)
                            && await provider.StatAsync(item, cancellationToken).ConfigureAwait(false) is { Value: Found found })
                        {
                            seen[i] = found.Entry;
                        }
                    }
                },
                CancellationToken.None);
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        using var builder = new DirectoryListingBuilder();
        for (int i = 0; i < items.Count; i++)
        {
            if (seen[i] is not { } entry)
            {
                continue;   // gone since, or not answered for: not there to act on
            }

            string name = FoundList.NameOf(items[i]);
            if (System.Text.Encoding.UTF8.GetByteCount(name) <= DirectoryListingBuilder.MaxNameBytes)
            {
                // Not hidden here: the search found it, so the tab shows it whatever the panel does with hidden files.
                builder.Add(name, entry.Kind, entry.Attributes & ~FileEntryAttributes.Hidden, entry.Size, entry.LastWriteUtcTicks);
            }
        }

        return new Listed(builder.Build(path));
    }

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<StatResult>(TryGet(path, out _)
            ? new Found(new EntrySnapshot(path, FileEntryKind.Directory, FileEntryAttributes.None, 0, 0, null, null))
            : new NotFound(path));

    /// <summary>Nothing is read through a list: whoever reads has the entry's own path.</summary>
    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<OpenReadResult>(new NotFound(path));
}
