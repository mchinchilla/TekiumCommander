using System.Buffers;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Modules;

namespace Tekium.Commander.Operations;

/// <summary>
/// Tests archives (docs/adr/0042 §5): lists every folder and reads every file to its end through the archive's
/// provider, which checks what its format lets it check (a zip entry's CRC, a gzip stream's CRC and length, a tar's
/// headers). Every damaged entry is reported; the walk goes on to the next.
/// </summary>
internal sealed class TestWalker(OperationContext context, ModuleCatalog catalog)
{
    private const int BufferSize = 256 * 1024;

    public async Task RunAsync(IReadOnlyList<VfsPath> archives)
    {
        List<(IFileSystemProvider Provider, EntrySnapshot Root, VfsPath Archive)> roots = [];
        foreach (VfsPath archive in archives)
        {
            if (!catalog.TryGetArchiveScheme(Walk.NameOf(archive), out string? scheme)
                || !context.TryProvider(VfsPath.Inside(archive, scheme), out IFileSystemProvider? provider))
            {
                context.Fail(archive, new Unreadable(archive, UnreadableReason.Unsupported));
                continue;
            }

            VfsPath root = VfsPath.Inside(archive, scheme);
            roots.Add((provider, new EntrySnapshot(root, FileEntryKind.Directory, FileEntryAttributes.None, 0, 0, null, null), archive));
        }

        context.BeginScan();
        foreach ((IFileSystemProvider provider, EntrySnapshot root, _) in roots)
        {
            await Walk.CountAsync(provider, root, context).ConfigureAwait(false);
        }

        context.EndScan();
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            foreach ((IFileSystemProvider provider, EntrySnapshot root, VfsPath archive) in roots)
            {
                if (context.Token.IsCancellationRequested || !await FolderAsync(provider, root.Path, archive, buffer).ConfigureAwait(false))
                {
                    context.Finish(OperationEnd.Cancelled);
                    return;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        context.Finish(OperationEnd.Completed);
    }

    /// <returns>False when cancelled.</returns>
    private async ValueTask<bool> FolderAsync(IFileSystemProvider provider, VfsPath folder, VfsPath archive, byte[] buffer)
    {
        context.Begin(folder);
        (List<EntrySnapshot>? children, ItemError error, bool cancelled) = await Walk.ChildrenAsync(provider, folder, context.Token).ConfigureAwait(false);
        if (cancelled)
        {
            return false;
        }

        if (children is null)
        {
            // The root unreadable is the archive unreadable: reported against the file the user picked.
            context.Fail(folder.Path == "/" ? archive : folder, error);
            return true;
        }

        foreach (EntrySnapshot child in children)
        {
            if (context.Token.IsCancellationRequested)
            {
                return false;
            }

            bool goOn = child.Kind switch
            {
                FileEntryKind.Directory => await FolderAsync(provider, child.Path, archive, buffer).ConfigureAwait(false),
                FileEntryKind.File => await FileAsync(provider, child.Path, buffer).ConfigureAwait(false),
                _ => true,   // a link holds no content to check
            };
            if (!goOn)
            {
                return false;
            }
        }

        return true;
    }

    /// <returns>False when cancelled.</returns>
    private async ValueTask<bool> FileAsync(IFileSystemProvider provider, VfsPath file, byte[] buffer)
    {
        context.Begin(file);
        OpenReadResult open = await provider.OpenReadAsync(file, context.Token).ConfigureAwait(false);
        (IReadHandle? handle, ItemError notOpened) = open switch
        {
            Opened opened => (opened.Handle, default(ItemError)),
            NotFound notFound => ((IReadHandle?)null, (ItemError)notFound),
            NotAFile notAFile => (null, notAFile),
            Denied denied => (null, denied),
            Locked locked => (null, locked),
            Unreadable unreadable => (null, unreadable),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled => (null, default),
        };
        if (handle is null)
        {
            if (open.Value is Cancelled)
            {
                return false;
            }

            context.Fail(file, notOpened);
            return true;
        }

        await using (handle.ConfigureAwait(false))
        {
            while (true)
            {
                ReadResult read = await handle.ReadAsync(buffer, context.Token).ConfigureAwait(false);
                ItemError? error = read switch
                {
                    BytesRead => null,
                    Unreadable unreadable => unreadable,
                    Unavailable unavailable => unavailable,
                    Failed failed => failed,
                    Cancelled => null,
                };
                if (read.Value is Cancelled)
                {
                    return false;
                }

                if (error is { } failure)
                {
                    context.Fail(file, failure);
                    return true;
                }

                int count = ((BytesRead)read.Value!).Count;
                if (count == 0)
                {
                    context.Done();
                    return true;
                }

                context.Advance(count);
            }
        }
    }
}
