using System.Buffers;
using System.Text;
using System.Threading.Channels;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Search;

namespace Tekium.Commander.Operations.Search;

/// <summary>
/// Finds files by name and text under a folder (docs/adr/0059), walking the tree directly: no index, nothing cached
/// (PLAN.md §2). Folders are listed by several threads at once, as many as the provider takes: the disk queues the
/// reads and the kernel's own cache serves them. Names are matched straight from the listing's bytes into a stack
/// buffer: a name that does not match costs no allocation. Links are neither followed nor entered.
/// </summary>
internal static class FileSearch
{
    /// <summary>Bytes read from a file at a time when looking for text.</summary>
    private const int ReadSize = 128 * 1024;

    /// <summary>Longest name decoded on the stack; a longer one (rare) is rented.</summary>
    private const int StackName = 512;

    /// <summary>
    /// Most folders listed at once. More threads than this lose time to each other in the kernel: on macOS (Apple
    /// Silicon, 14 cores, warm tree) 1 thread lists 4 200 folders in 289 ms, 6–8 in ~95 ms, 12 in 138 ms and 14 in
    /// 168 ms (docs/adr/0059).
    /// </summary>
    internal const int MaxWidth = 8;

    /// <summary>How many folders are listed at once on <paramref name="provider"/>: as many as it takes, up to <see cref="MaxWidth"/>.</summary>
    public static int WidthFor(IFileSystemProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return Math.Clamp(provider.MaxConcurrentTransfers, 1, Math.Clamp(Environment.ProcessorCount, 2, MaxWidth));
    }

    /// <summary>
    /// Searches under <paramref name="root"/> until done or cancelled; what is found goes to <paramref name="sink"/>
    /// as it is found, in no set order. Never throws for I/O: a folder or file that cannot be read is counted in
    /// <paramref name="progress"/> and the search goes on.
    /// </summary>
    public static async Task RunAsync(
        IFileSystemProvider provider, VfsPath root, SearchQuery query, ISearchSink sink, SearchProgress progress, CancellationToken cancellationToken, int width = 0)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(progress);
        Channel<PendingFolder> folders = Channel.CreateUnbounded<PendingFolder>(new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });
        var walk = new Walk(provider, query, sink, progress, folders.Writer, cancellationToken);
        walk.Add(new PendingFolder(root, 0));
        using CancellationTokenRegistration stop = cancellationToken.Register(static state => ((ChannelWriter<PendingFolder>)state!).TryComplete(), folders.Writer);
        width = width > 0 ? width : WidthFor(provider);
        var workers = new Task[width];
        for (int i = 0; i < width; i++)
        {
            workers[i] = Task.Run(() => walk.WorkAsync(folders.Reader), CancellationToken.None);
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private readonly record struct PendingFolder(VfsPath Path, int Level);

    /// <summary>One search's shared state: the folders still to list, and how many are not finished.</summary>
    private sealed class Walk(
        IFileSystemProvider provider, SearchQuery query, ISearchSink sink, SearchProgress progress, ChannelWriter<PendingFolder> pending, CancellationToken cancellationToken)
    {
        private int _unfinished;

        public void Add(PendingFolder folder)
        {
            Interlocked.Increment(ref _unfinished);
            if (!pending.TryWrite(folder))
            {
                Done();   // cancelled: the channel takes no more
            }
        }

        private void Done()
        {
            if (Interlocked.Decrement(ref _unfinished) == 0)
            {
                pending.TryComplete();
            }
        }

        public async Task WorkAsync(ChannelReader<PendingFolder> folders)
        {
            ContentScanner? scanner = query.Content?.CreateScanner();
            byte[]? buffer = scanner is null ? null : ArrayPool<byte>.Shared.Rent(ReadSize);
            try
            {
                while (await folders.WaitToReadAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    while (folders.TryRead(out PendingFolder folder))
                    {
                        if (!cancellationToken.IsCancellationRequested)
                        {
                            await VisitAsync(folder, scanner, buffer).ConfigureAwait(false);
                        }

                        Done();
                    }
                }
            }
            finally
            {
                if (buffer is not null)
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }

        private async Task VisitAsync(PendingFolder folder, ContentScanner? scanner, byte[]? buffer)
        {
            progress.Entered(folder.Path);
            // The full listing, not names first: on Unix a names-only read reports a link to a folder as a folder (its
            // kind comes from following it), and the walk would go round a link to a parent. On a warm tree the two
            // cost the same here (93–112 ms against 89 ms for 4 200 folders, docs/adr/0059).
            ListResult result = await provider.ListAsync(folder.Path, cancellationToken).ConfigureAwait(false);
            DirectoryListing? listing = result switch
            {
                Listed listed => listed.Listing,
                Incomplete partial => partial.Listing,   // what was read is searched; the rest is unread
                NotFound or NotADirectory or Denied or Unreadable or Unavailable or Failed or Cancelled => null,
            };
            if (result.Value is not (Listed or Cancelled))
            {
                progress.Missed();
            }

            if (listing is null)
            {
                return;
            }

            using (listing)
            {
                bool deeper = query.Depth < 0 || folder.Level < query.Depth;
                int files = 0;
                List<VfsPath>? toRead = null;
                for (int i = 0; i < listing.Count && !cancellationToken.IsCancellationRequested; i++)
                {
                    ref readonly FileEntry entry = ref listing[i];
                    bool isDirectory = entry.Kind == FileEntryKind.Directory;
                    if (!isDirectory)
                    {
                        files++;
                    }

                    VfsPath? child = null;
                    if (isDirectory && deeper)
                    {
                        child = VfsPaths.Child(folder.Path, listing.GetName(i));
                        Add(new PendingFolder(child.Value, folder.Level + 1));
                    }

                    // With text to find, only files are candidates, and their text is read after the listing is let go.
                    if ((isDirectory && query.Content is not null) || !NameMatches(listing.GetNameUtf8(i)))
                    {
                        continue;
                    }

                    VfsPath path = child ?? VfsPaths.Child(folder.Path, listing.GetName(i));
                    if (query.Content is null)
                    {
                        sink.Found(path, isDirectory);
                    }
                    else if (entry.Kind == FileEntryKind.File)
                    {
                        (toRead ??= []).Add(path);
                    }
                }

                progress.Looked(files);
                if (toRead is null)
                {
                    return;
                }

                foreach (VfsPath path in toRead)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    bool? holds = await HoldsTextAsync(path, scanner!, buffer!).ConfigureAwait(false);
                    if (holds is null)
                    {
                        progress.Missed();
                    }
                    else if (holds.Value != query.NotContaining)
                    {
                        sink.Found(path, isDirectory: false);
                    }
                }
            }
        }

        private bool NameMatches(ReadOnlySpan<byte> utf8)
        {
            if (query.Names.IsAll)
            {
                return true;
            }

            if (utf8.Length > StackName)
            {
                char[] rented = ArrayPool<char>.Shared.Rent(Encoding.UTF8.GetMaxCharCount(utf8.Length));
                int length = Encoding.UTF8.GetChars(utf8, rented);
                bool matches = query.Names.Matches(rented.AsSpan(0, length));
                ArrayPool<char>.Shared.Return(rented);
                return matches;
            }

            Span<char> name = stackalloc char[StackName + 1];
            return query.Names.Matches(name[..Encoding.UTF8.GetChars(utf8, name)]);
        }

        /// <summary>Whether the file holds the text; null when it could not be read to the end or to the text.</summary>
        private async Task<bool?> HoldsTextAsync(VfsPath path, ContentScanner scanner, byte[] buffer)
        {
            OpenReadResult opened = await provider.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (opened.Value is not Opened { Handle: { } handle })
            {
                return null;
            }

            await using (handle.ConfigureAwait(false))
            {
                scanner.Reset();
                while (true)
                {
                    ReadResult read = await handle.ReadAsync(buffer.AsMemory(0, ReadSize), cancellationToken).ConfigureAwait(false);
                    switch (read.Value)
                    {
                        case BytesRead { Count: 0 }:
                            return scanner.Finish();
                        case BytesRead bytes:
                            if (scanner.Push(buffer.AsSpan(0, bytes.Count)))
                            {
                                return true;
                            }

                            break;
                        case Unreadable or Unavailable or Failed or Cancelled:
                            return null;
                    }
                }
            }
        }
    }
}
