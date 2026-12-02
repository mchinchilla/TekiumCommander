using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Operations;

/// <summary>
/// Deletes entries: to the trash, one call per entry (undoable), or permanently, depth first, one entry at a time.
/// A link is deleted as itself and never walked into (docs/adr/0013).
/// </summary>
internal sealed class DeleteWalker(OperationContext context, bool permanent)
{
    public async Task RunAsync(IReadOnlyList<VfsPath> items)
    {
        List<(IFileSystemProvider Provider, EntrySnapshot Entry)> roots = [];
        context.BeginScan();
        foreach (VfsPath item in items)
        {
            if (!context.TryProvider(item, out IFileSystemProvider? provider))
            {
                context.Fail(item, new NotFound(item));
                continue;
            }

            StatResult stat = await provider.StatAsync(item, context.Token).ConfigureAwait(false);
            EntrySnapshot? entry = stat switch
            {
                Found found => found.Entry,
                NotFound notFound => Failing(item, notFound),
                Denied denied => Failing(item, denied),
                Unreadable unreadable => Failing(item, unreadable),
                Unavailable unavailable => Failing(item, unavailable),
                Failed failed => Failing(item, failed),
                Cancelled => null,
            };
            if (stat.Value is Cancelled)
            {
                context.Finish(OperationEnd.Cancelled);
                return;
            }

            if (entry is not { } root)
            {
                continue;
            }

            roots.Add((provider, root));
            if (permanent)
            {
                await Walk.CountAsync(provider, root, context).ConfigureAwait(false);
            }
            else
            {
                context.Found(1, 0);
            }
        }

        context.EndScan();
        foreach ((IFileSystemProvider provider, EntrySnapshot entry) in roots)
        {
            if (context.Token.IsCancellationRequested)
            {
                context.Finish(OperationEnd.Cancelled);
                return;
            }

            if (provider is not IWritableFileSystemProvider writable)
            {
                context.Fail(entry.Path, new NotWritable(entry.Path));
                continue;
            }

            Step step;
            if (permanent)
            {
                int before = context.Report.Done;
                step = await DeleteTreeAsync(writable, entry).ConfigureAwait(false);
                if (context.Report.Done > before)
                {
                    context.Journal.Lost.Add(new NotUndoable(entry.Path, NotUndoableReason.DeletedPermanently));
                }
            }
            else
            {
                step = await TrashAsync(writable, entry).ConfigureAwait(false);
            }

            if (step == Step.Stop)
            {
                context.Finish(OperationEnd.Cancelled);
                return;
            }
        }

        context.Finish(OperationEnd.Completed);
    }

    private async ValueTask<Step> TrashAsync(IWritableFileSystemProvider provider, EntrySnapshot entry)
    {
        context.Begin(entry.Path);
        if (provider is not ITrashFileSystemProvider trash)
        {
            return Unavailable(entry.Path);
        }

        TrashResult result = await trash.TrashAsync(entry.Path, context.Token).ConfigureAwait(false);
        return result switch
        {
            Trashed trashed => Trashed(trashed.Entry),
            NoTrash => Unavailable(entry.Path),
            NotFound notFound => Fail(entry.Path, notFound),
            Denied denied => Fail(entry.Path, denied),
            Locked locked => Fail(entry.Path, locked),
            Failed failed => Fail(entry.Path, failed),
            Cancelled => Step.Stop,
        };
    }

    private Step Unavailable(VfsPath path)
    {
        context.Fail(path, new TrashUnavailable(path));
        return Step.NotDone;
    }

    private async ValueTask<Step> DeleteTreeAsync(IWritableFileSystemProvider provider, EntrySnapshot entry)
    {
        context.Begin(entry.Path);
        if (entry.Kind == FileEntryKind.Directory)
        {
            (List<EntrySnapshot>? children, ItemError error, bool cancelled) = await Walk.ChildrenAsync(provider, entry.Path, context.Token).ConfigureAwait(false);
            if (cancelled)
            {
                return Step.Stop;
            }

            if (children is null)
            {
                return Fail(entry.Path, error);
            }

            bool emptied = true;
            foreach (EntrySnapshot child in children)
            {
                if (context.Token.IsCancellationRequested)
                {
                    return Step.Stop;
                }

                Step step = await DeleteTreeAsync(provider, child).ConfigureAwait(false);
                if (step == Step.Stop)
                {
                    return Step.Stop;
                }

                emptied &= step == Step.Done;
            }

            if (!emptied)
            {
                return Step.NotDone;   // what failed inside is reported; the folder stays to hold it
            }
        }

        DeleteResult deleted = await provider.DeleteAsync(entry.Path, context.Token).ConfigureAwait(false);
        return deleted switch
        {
            Deleted => Gone(),
            NotFound => Step.Done,
            NotEmpty notEmpty => Fail(entry.Path, notEmpty),
            Denied denied => Fail(entry.Path, denied),
            Locked locked => Fail(entry.Path, locked),
            Unavailable unavailable => Fail(entry.Path, unavailable),
            Failed failed => Fail(entry.Path, failed),
            Cancelled => Step.Stop,
        };
    }

    private Step Gone()
    {
        context.Done();
        return Step.Done;
    }

    private Step Trashed(TrashedEntry entry)
    {
        context.Journal.Steps.Add(new UndoTrash(entry));
        return Gone();
    }

    private Step Fail(VfsPath path, ItemError error)
    {
        context.Fail(path, error);
        return Step.NotDone;
    }

    private EntrySnapshot? Failing(VfsPath path, ItemError error)
    {
        context.Fail(path, error);
        return null;
    }
}
