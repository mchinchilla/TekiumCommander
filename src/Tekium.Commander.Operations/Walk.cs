using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Packing;

namespace Tekium.Commander.Operations;

/// <summary>Tree walking shared by the walkers: snapshots of a folder's children, and the first count for progress.</summary>
internal static class Walk
{
    /// <summary>
    /// The children of a folder as self-contained snapshots, or the error that prevented listing it. Identity and
    /// permission bits are not in a listing: a conflict stats the entry when it needs them.
    /// </summary>
    public static async ValueTask<(List<EntrySnapshot>? Children, ItemError Error, bool Cancelled)> ChildrenAsync(
        IFileSystemProvider provider,
        VfsPath folder,
        CancellationToken cancellationToken)
    {
        ListResult result = await provider.ListAsync(folder, cancellationToken).ConfigureAwait(false);
        (DirectoryListing? listing, ItemError error, bool cancelled) = result switch
        {
            Listed listed => (listed.Listing, default(ItemError), false),
            Incomplete partial => ((DirectoryListing?)null, (ItemError)new Failed(folder, partial.NativeErrorCode), false),
            NotFound notFound => (null, notFound, false),
            NotADirectory => (null, new NotAFile(folder), false),
            Denied denied => (null, denied, false),
            Unreadable unreadable => (null, unreadable, false),
            Unavailable unavailable => (null, unavailable, false),
            Failed failed => (null, failed, false),
            Cancelled => (null, default, true),
        };

        // An incomplete listing is not walked: a move must not delete a folder it could not fully read.
        if (result.Value is Incomplete incomplete)
        {
            incomplete.Listing.Dispose();
        }

        if (listing is null)
        {
            return (null, error, cancelled);
        }

        using (listing)
        {
            var children = new List<EntrySnapshot>(listing.Count);
            for (int i = 0; i < listing.Count; i++)
            {
                ref readonly FileEntry entry = ref listing[i];
                VfsPath path = Core.Paths.VfsPaths.Child(folder, listing.GetName(i));
                children.Add(new EntrySnapshot(path, entry.Kind, entry.Attributes, entry.Size, entry.LastWriteUtcTicks, null, null));
            }

            return (children, default, false);
        }
    }

    /// <summary>
    /// Counts files and bytes under an entry for progress totals. Unreadable folders count as what was read. What a
    /// pack leaves out (docs/adr/0047) is not counted, so its progress still reaches the end.
    /// </summary>
    public static async ValueTask CountAsync(IFileSystemProvider provider, EntrySnapshot entry, OperationContext context, PackExclusions exclude = default)
    {
        if (exclude.Any && exclude.Excludes(NameOf(entry.Path), entry.Kind))
        {
            return;
        }

        if (entry.Kind != FileEntryKind.Directory)
        {
            context.Found(1, entry.Size);
            return;
        }

        (List<EntrySnapshot>? children, _, bool cancelled) = await ChildrenAsync(provider, entry.Path, context.Token).ConfigureAwait(false);
        if (children is null || cancelled)
        {
            return;
        }

        foreach (EntrySnapshot child in children)
        {
            if (context.Token.IsCancellationRequested)
            {
                return;
            }

            await CountAsync(provider, child, context, exclude).ConfigureAwait(false);
        }
    }

    /// <summary>Last path segment: the name an entry keeps when it is copied or moved.</summary>
    public static string NameOf(VfsPath path) =>
        Core.Paths.VfsPaths.TryGetParent(path, out _, out string? name) && name is not null ? name : path.Path;
}
