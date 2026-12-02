using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.Operations;

/// <summary>
/// Plays a journal backwards. Never destroys what changed after the operation: a created file that was edited stays,
/// a place that something else took is not overwritten. What cannot be undone is reported, not hidden.
/// </summary>
internal sealed class UndoPlayer(OperationContext context)
{
    public async Task RunAsync(UndoJournal journal)
    {
        context.Report.NotUndone.AddRange(journal.Lost);
        context.Found(journal.Steps.Count, 0);
        for (int i = journal.Steps.Count - 1; i >= 0; i--)
        {
            if (context.Token.IsCancellationRequested
                || await UndoAsync(journal.Steps[i]).ConfigureAwait(false) == Step.Stop)
            {
                context.Finish(OperationEnd.Cancelled);
                return;
            }
        }

        context.Finish(OperationEnd.Completed);
    }

    private ValueTask<Step> UndoAsync(UndoStep step) => step switch
    {
        UndoCreatedFile created => RemoveCreatedAsync(created.Created),
        UndoCreatedDirectory folder => RemoveFolderAsync(folder.Path),
        UndoMove moved => MoveBackAsync(moved.Current, moved.Original),
        UndoRemovedDirectory removed => RecreateAsync(removed.Original),
        UndoTrash trashed => RestoreAsync(trashed.Entry),
    };

    private async ValueTask<Step> RemoveCreatedAsync(EntrySnapshot created)
    {
        if (!Writable(created.Path, out IWritableFileSystemProvider? provider))
        {
            return Step.NotDone;
        }

        StatResult stat = await provider.StatAsync(created.Path, context.Token).ConfigureAwait(false);
        return stat switch
        {
            Found found when Unchanged(found.Entry, created) => await DeleteAsync(provider, created.Path, SkipReason.ChangedSince).ConfigureAwait(false),
            Found => Skip(created.Path, SkipReason.ChangedSince),
            NotFound => Undone(),
            Denied denied => Fail(created.Path, denied),
            Unreadable unreadable => Fail(created.Path, unreadable),
            Unavailable unavailable => Fail(created.Path, unavailable),
            Failed failed => Fail(created.Path, failed),
            Cancelled => Step.Stop,
        };
    }

    private async ValueTask<Step> RemoveFolderAsync(VfsPath path) =>
        Writable(path, out IWritableFileSystemProvider? provider)
            ? await DeleteAsync(provider, path, SkipReason.NoLongerEmpty).ConfigureAwait(false)
            : Step.NotDone;

    private async ValueTask<Step> MoveBackAsync(VfsPath current, VfsPath original)
    {
        if (!Writable(current, out IWritableFileSystemProvider? from) || !Writable(original, out IWritableFileSystemProvider? to))
        {
            return Step.NotDone;
        }

        if (ReferenceEquals(from, to) && VfsPaths.SameFileSystem(current, original))
        {
            RenameResult renamed = await from.RenameAsync(current, original, RenameMode.NoReplace, context.Token).ConfigureAwait(false);
            Step? ended = renamed switch
            {
                Renamed => Undone(),
                CrossDevice => null,
                AlreadyExists => Skip(current, SkipReason.PlaceTaken),
                NotFound notFound => Fail(current, notFound),
                Denied denied => Fail(current, denied),
                Locked locked => Fail(current, locked),
                InvalidName invalid => Fail(current, invalid),
                Unavailable unavailable => Fail(current, unavailable),
                Failed failed => Fail(current, failed),
                Cancelled => Step.Stop,
            };
            if (ended is { } step)
            {
                return step;
            }
        }

        // Across volumes (or providers) the move was a copy and a delete; so is its undo, through a temporary like any
        // copy (docs/adr/0013 rule 1), placed without replacing.
        if (!Core.Paths.VfsPaths.TryGetParent(original, out VfsPath folder, out _))
        {
            return Fail(original, new NotFound(original));
        }

        VfsPath temporary = Core.Paths.VfsPaths.Child(folder, TransferWalker.TemporaryName());
        CopyFileResult copied = await StreamedCopy.CopyAsync(from, current, to, temporary, context, context.Token).ConfigureAwait(false);
        return copied switch
        {
            Copied => await PlaceBackAsync(from, current, to, temporary, original).ConfigureAwait(false),
            AlreadyExists => Skip(current, SkipReason.PlaceTaken),
            NotFound notFound => Fail(current, notFound),
            NotAFile notAFile => Fail(current, notAFile),
            Denied denied => Fail(current, denied),
            Locked locked => Fail(current, locked),
            NoSpace noSpace => Fail(current, noSpace),
            InvalidName invalid => Fail(current, invalid),
            Unreadable unreadable => Fail(current, unreadable),
            Unavailable unavailable => Fail(current, unavailable),
            Failed failed => Fail(current, failed),
            Cancelled => Step.Stop,
        };
    }

    private async ValueTask<Step> PlaceBackAsync(
        IWritableFileSystemProvider from,
        VfsPath current,
        IWritableFileSystemProvider to,
        VfsPath temporary,
        VfsPath original)
    {
        RenameResult renamed = await to.RenameAsync(temporary, original, RenameMode.NoReplace, CancellationToken.None).ConfigureAwait(false);
        Step? kept = renamed switch
        {
            Renamed => null,
            AlreadyExists => Skip(current, SkipReason.PlaceTaken),
            NotFound notFound => Fail(current, notFound),
            CrossDevice => Fail(current, new Failed(original, 18)),
            Denied denied => Fail(current, denied),
            Locked locked => Fail(current, locked),
            InvalidName invalid => Fail(current, invalid),
            Unavailable unavailable => Fail(current, unavailable),
            Failed failed => Fail(current, failed),
            Cancelled => Step.Stop,
        };
        if (kept is { } step)
        {
            await to.DeleteAsync(temporary, CancellationToken.None).ConfigureAwait(false);
            return step;
        }

        return await DeleteAsync(from, current, SkipReason.ChangedSince).ConfigureAwait(false);
    }

    private async ValueTask<Step> RecreateAsync(VfsPath original)
    {
        if (!Writable(original, out IWritableFileSystemProvider? provider))
        {
            return Step.NotDone;
        }

        CreateDirectoryResult created = await provider.CreateDirectoryAsync(original, context.Token).ConfigureAwait(false);
        return created switch
        {
            DirectoryCreated or AlreadyExists => Undone(),
            NotFound notFound => Fail(original, notFound),
            Denied denied => Fail(original, denied),
            NoSpace noSpace => Fail(original, noSpace),
            InvalidName invalid => Fail(original, invalid),
            Unavailable unavailable => Fail(original, unavailable),
            Failed failed => Fail(original, failed),
            Cancelled => Step.Stop,
        };
    }

    private async ValueTask<Step> RestoreAsync(TrashedEntry entry)
    {
        if (!Writable(entry.Original, out IWritableFileSystemProvider? provider))
        {
            return Step.NotDone;
        }

        if (provider is not ITrashFileSystemProvider trash)
        {
            return Fail(entry.Original, new TrashUnavailable(entry.Original));
        }

        RestoreResult restored = await trash.RestoreAsync(entry, context.Token).ConfigureAwait(false);
        return restored switch
        {
            Restored => Undone(),
            AlreadyExists => Skip(entry.Original, SkipReason.PlaceTaken),
            NotFound notFound => Fail(entry.Original, notFound),
            Denied denied => Fail(entry.Original, denied),
            Failed failed => Fail(entry.Original, failed),
            Cancelled => Step.Stop,
        };
    }

    private async ValueTask<Step> DeleteAsync(IWritableFileSystemProvider provider, VfsPath path, SkipReason whenNotEmpty)
    {
        DeleteResult deleted = await provider.DeleteAsync(path, context.Token).ConfigureAwait(false);
        return deleted switch
        {
            Deleted or NotFound => Undone(),
            NotEmpty => Skip(path, whenNotEmpty),
            Denied denied => Fail(path, denied),
            Locked locked => Fail(path, locked),
            Unavailable unavailable => Fail(path, unavailable),
            Failed failed => Fail(path, failed),
            Cancelled => Step.Stop,
        };
    }

    private Step Undone()
    {
        context.Done();
        return Step.Done;
    }

    private static bool Unchanged(in EntrySnapshot now, in EntrySnapshot then) =>
        now.Kind == then.Kind
        && now.Size == then.Size
        && now.LastWriteUtcTicks == then.LastWriteUtcTicks
        && (now.Identity is null || then.Identity is null || now.Identity == then.Identity);

    private bool Writable(VfsPath path, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IWritableFileSystemProvider? provider)
    {
        if (context.TryProvider(path, out IFileSystemProvider? found) && found is IWritableFileSystemProvider writable)
        {
            provider = writable;
            return true;
        }

        context.Fail(path, new NotWritable(path));
        provider = null;
        return false;
    }

    private Step Skip(VfsPath path, SkipReason reason)
    {
        context.Skip(path, reason);
        return Step.NotDone;
    }

    private Step Fail(VfsPath path, ItemError error)
    {
        context.Fail(path, error);
        return Step.NotDone;
    }
}
