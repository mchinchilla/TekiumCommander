using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.Operations;

/// <summary>
/// Adds up what is under a folder (docs/adr/0057), on any file system. One listing per folder, read and let go: only a
/// subfolder costs an allocation (its path), never a file. Links are neither followed nor counted, so a link to a
/// parent cannot loop and a link to a big file adds nothing. Nothing is kept: each measurement lists again.
/// </summary>
internal static class FolderSizer
{
    public static async ValueTask<FolderSizeResult> MeasureAsync(IFileSystemProvider provider, VfsPath folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        long bytes = 0;
        long files = 0;
        long folders = 0;
        long unread = 0;
        var pending = new Stack<VfsPath>();
        pending.Push(folder);
        while (pending.TryPop(out VfsPath current))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new FolderSizeCancelled();
            }

            ListResult result = await provider.ListAsync(current, cancellationToken).ConfigureAwait(false);
            DirectoryListing? listing = result switch
            {
                Listed listed => listed.Listing,
                Incomplete partial => partial.Listing,   // what was read counts; the rest is unread
                NotFound or NotADirectory or Denied or Unreadable or Unavailable or Failed => null,
                Cancelled => null,
            };
            if (result.Value is Cancelled)
            {
                return new FolderSizeCancelled();
            }

            if (listing is null || result.Value is Incomplete)
            {
                unread++;
            }

            if (listing is null)
            {
                continue;
            }

            using (listing)
            {
                for (int i = 0; i < listing.Count; i++)
                {
                    ref readonly FileEntry entry = ref listing[i];
                    if (entry.Kind == FileEntryKind.Directory)
                    {
                        folders++;
                        pending.Push(VfsPaths.Child(current, listing.GetName(i)));
                    }
                    else if (entry.Kind == FileEntryKind.File)
                    {
                        files++;
                        bytes += entry.Size;
                    }
                }
            }
        }

        return new FolderSize(bytes, files, folders, unread);
    }
}
