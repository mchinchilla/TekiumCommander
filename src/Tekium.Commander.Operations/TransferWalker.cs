using System.Globalization;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.Operations;

/// <summary>
/// Copies or moves entries into a folder (docs/adr/0013). Every file is written to a temporary sibling and renamed into
/// place, so nothing is ever left truncated under its real name; a move deletes its source only once the copy is in
/// place; one entry's failure is reported and the walk goes on.
/// <para>
/// Up to <see cref="TransferWidth"/> files at once (docs/adr/0024): one walk handles folders in order, and each file runs
/// its whole cycle as a task holding one slot. A folder waits for its files before it ends, so a move deletes its
/// source only after them and the journal keeps a folder before its contents. Width 1 is this same path, with each file
/// awaited where it starts: nothing overlaps it, not even the walk. Above 1 the walk's own calls (a folder's mkdir, its
/// listing) go alongside the files in flight.
/// </para>
/// </summary>
internal sealed class TransferWalker(OperationContext context, bool move, int? forcedWidth) : IDisposable
{
    private const int MaxAlternatives = 10_000;

    /// <summary>Files at once: forced by a test, or <see cref="TransferWidth.Of"/> the providers once known.</summary>
    private int _width = 1;

    /// <summary>One per file in flight. The walk never holds one, and a file holds one and waits for no other.</summary>
    private SemaphoreSlim _slots = new(1, 1);

    /// <summary>Identities of the target folder and its ancestors: a source folder among them would go into itself.</summary>
    private HashSet<EntryIdentity> _targetLineage = [];

    /// <summary>
    /// Identities of the folders this operation created. Reaching one of them as a source means the walk is reading its
    /// own output (a target reached through a link into the source): it stops there instead of growing without end.
    /// </summary>
    private readonly HashSet<EntryIdentity> _created = [];

    /// <param name="sources">The entries to copy or move.</param>
    /// <param name="targetDirectory">The folder they go into.</param>
    /// <param name="names">
    /// The name each source takes there, in the same order; by default its own. Unpacking gives an archive's root the
    /// archive's name without its suffix (docs/adr/0042 §2).
    /// </param>
    public async Task RunAsync(IReadOnlyList<VfsPath> sources, VfsPath targetDirectory, IReadOnlyList<string>? names = null)
    {
        if (!context.TryProvider(targetDirectory, out IFileSystemProvider? target) || target is not IWritableFileSystemProvider writable)
        {
            foreach (VfsPath source in sources)
            {
                context.Fail(source, new NotWritable(targetDirectory));
            }

            context.Finish(OperationEnd.Completed);
            return;
        }

        List<(IFileSystemProvider Provider, EntrySnapshot Entry, string Name, VfsPath Source)>? roots = await ResolveSourcesAsync(sources, names).ConfigureAwait(false);
        if (roots is null)
        {
            context.Finish(OperationEnd.Cancelled);
            return;
        }

        IFileSystemProvider[] from = new IFileSystemProvider[roots.Count];
        for (int i = 0; i < roots.Count; i++)
        {
            from[i] = roots[i].Provider;
        }

        _width = forcedWidth ?? TransferWidth.Of(writable, from);
        if (_width != 1)
        {
            _slots.Dispose();
            _slots = new SemaphoreSlim(_width, _width);
        }

        _targetLineage = await LineageAsync(writable, targetDirectory).ConfigureAwait(false);
        context.BeginScan();
        foreach ((IFileSystemProvider provider, EntrySnapshot entry, _, _) in roots)
        {
            await Walk.CountAsync(provider, entry, context).ConfigureAwait(false);
        }

        context.EndScan();
        List<Task<Step>> running = [];
        bool stopped = false;
        foreach ((IFileSystemProvider provider, EntrySnapshot entry, string name, VfsPath source) in roots)
        {
            if (context.Token.IsCancellationRequested
                || await StartAsync(running, provider, entry, writable, targetDirectory, name, source).ConfigureAwait(false) == Step.Stop)
            {
                stopped = true;
                break;
            }
        }

        // Never finished with files still in flight: their results, and their temporary files, are this operation's.
        (bool filesStopped, _) = await JoinAsync(running).ConfigureAwait(false);
        context.Finish(stopped || filesStopped ? OperationEnd.Cancelled : OperationEnd.Completed);
    }

    public void Dispose() => _slots.Dispose();

    /// <summary>
    /// Starts one entry. A file runs as a task once a slot is free, its result collected by <see cref="JoinAsync"/>; the
    /// rest (folders, links) runs here, in walk order. <c>source</c> is set for one of the operation's own sources, as
    /// the caller gave it: once it is done, the observer hears so.
    /// </summary>
    /// <returns>
    /// The entry's step when it ran here (a file too, at width 1); <see cref="Step.Done"/> once a file started; Stop
    /// when stopped.
    /// </returns>
    private async ValueTask<Step> StartAsync(
        List<Task<Step>> running, IFileSystemProvider from, EntrySnapshot entry, IWritableFileSystemProvider to, VfsPath folder, string name, VfsPath? source = null)
    {
        if (entry.Kind != FileEntryKind.File)
        {
            return Reported(await TransferAsync(from, entry, to, folder, name).ConfigureAwait(false), source);
        }

        // Not cancellable: a slot frees as soon as a file ends, and a stop ends every file in flight.
        await _slots.WaitAsync().ConfigureAwait(false);
        if (context.Token.IsCancellationRequested)
        {
            _slots.Release();
            return Step.Stop;
        }

        Task<Step> file = FileTaskAsync(from, entry, to, folder, name, source);
        if (_width == 1)
        {
            // Nothing overlaps it, not even the walk's next folder: one call at a time is all a width of 1 promises.
            return await file.ConfigureAwait(false);
        }

        running.Add(file);
        return Step.Done;
    }

    private async Task<Step> FileTaskAsync(IFileSystemProvider from, EntrySnapshot entry, IWritableFileSystemProvider to, VfsPath folder, string name, VfsPath? source)
    {
        try
        {
            Step step = Reported(await TransferAsync(from, entry, to, folder, name).ConfigureAwait(false), source);
            if (step == Step.Stop)
            {
                context.Stop();   // a cancel answered to a question, or a cancelled call: the others stop too
            }

            return step;
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>Tells the observer that one of the operation's own sources is done, when it is one and it is.</summary>
    private Step Reported(Step step, VfsPath? source)
    {
        if (step == Step.Done && source is { } done)
        {
            context.SourceDone(done);
        }

        return step;
    }

    /// <summary>Waits for every file started in one folder.</summary>
    /// <returns>Whether one stopped, and whether all of them were done.</returns>
    private static async ValueTask<(bool Stopped, bool Complete)> JoinAsync(List<Task<Step>> running)
    {
        Step[] steps = await Task.WhenAll(running).ConfigureAwait(false);
        bool stopped = false;
        bool complete = true;
        foreach (Step step in steps)
        {
            stopped |= step == Step.Stop;
            complete &= step == Step.Done;
        }

        return (stopped, complete);
    }

    /// <returns>The sources that exist, or null when cancelled.</returns>
    private async Task<List<(IFileSystemProvider, EntrySnapshot, string, VfsPath)>?> ResolveSourcesAsync(IReadOnlyList<VfsPath> sources, IReadOnlyList<string>? names)
    {
        List<(IFileSystemProvider, EntrySnapshot, string, VfsPath)> roots = [];
        for (int i = 0; i < sources.Count; i++)
        {
            VfsPath source = sources[i];
            if (!context.TryProvider(source, out IFileSystemProvider? provider))
            {
                context.Fail(source, new NotFound(source));
                continue;
            }

            StatResult stat = await provider.StatAsync(source, context.Token).ConfigureAwait(false);
            EntrySnapshot? entry = stat switch
            {
                Found found => found.Entry,
                NotFound notFound => Failing(source, notFound),
                Denied denied => Failing(source, denied),
                Unreadable unreadable => Failing(source, unreadable),
                Unavailable unavailable => Failing(source, unavailable),
                Failed failed => Failing(source, failed),
                Cancelled => null,
            };
            if (entry is { } root)
            {
                roots.Add((provider, root, names?[i] ?? Walk.NameOf(root.Path), source));
            }
            else if (stat.Value is Cancelled)
            {
                return null;
            }
        }

        return roots;
    }

    private ValueTask<Step> TransferAsync(IFileSystemProvider from, EntrySnapshot entry, IWritableFileSystemProvider to, VfsPath folder, string name)
    {
        // A file's own progress only at width 1: with several in flight, their bytes cannot be told apart.
        context.Begin(entry.Path, entry.Kind == FileEntryKind.File && _width == 1 ? entry.Size : 0);
        return entry.Kind switch
        {
            FileEntryKind.File => FileAsync(from, entry, to, folder, name),
            FileEntryKind.Directory => FolderAsync(from, entry, to, folder, name),
            _ => Skipped(entry.Path, SkipReason.Link),
        };
    }

    // ---- folders ----

    private async ValueTask<Step> FolderAsync(IFileSystemProvider from, EntrySnapshot entry, IWritableFileSystemProvider to, VfsPath folder, string name)
    {
        VfsPath target = VfsPaths.Child(folder, name);
        // One provider can serve many servers: renaming or copying by the provider itself needs one file system.
        bool sameProvider = ReferenceEquals(from, to) && VfsPaths.SameFileSystem(entry.Path, target);
        if (sameProvider && VfsPaths.IsSameOrUnder(target, entry.Path))
        {
            return await Skipped(entry.Path, target == entry.Path ? SkipReason.SameEntry : SkipReason.IntoItself).ConfigureAwait(false);
        }

        // The same check by identity: catches another spelling of the path, and the walk reaching its own output.
        if (sameProvider)
        {
            entry = await CompleteAsync(from, entry).ConfigureAwait(false);
            if (entry.Identity is { } identity && (_targetLineage.Contains(identity) || _created.Contains(identity)))
            {
                return await Skipped(entry.Path, SkipReason.IntoItself).ConfigureAwait(false);
            }
        }

        if (move && sameProvider)
        {
            RenameResult renamed = await to.RenameAsync(entry.Path, target, RenameMode.NoReplace, context.Token).ConfigureAwait(false);
            Step? moved = renamed switch
            {
                Renamed => Moved(target, entry.Path),
                AlreadyExists or CrossDevice => null,   // merge into the existing folder, or copy across volumes, entry by entry
                NotFound notFound => Fail(entry.Path, notFound),
                Denied denied => Fail(entry.Path, denied),
                Locked locked => Fail(entry.Path, locked),
                InvalidName invalid => Fail(entry.Path, invalid),
                Unavailable unavailable => Fail(entry.Path, unavailable),
                Failed failed => Fail(entry.Path, failed),
                Cancelled => Step.Stop,
            };
            if (moved is { } step)
            {
                return step;
            }
        }

        Step placed = await PlaceFolderAsync(from, entry, to, target).ConfigureAwait(false);
        if (placed != Step.Done)
        {
            return placed;
        }

        (List<EntrySnapshot>? children, ItemError error, bool cancelled) = await Walk.ChildrenAsync(from, entry.Path, context.Token).ConfigureAwait(false);
        if (cancelled)
        {
            return Step.Stop;
        }

        if (children is null)
        {
            return Fail(entry.Path, error);
        }

        bool complete = true;
        bool stopped = false;
        List<Task<Step>> running = [];
        foreach (EntrySnapshot child in children)
        {
            if (context.Token.IsCancellationRequested)
            {
                stopped = true;
                break;
            }

            Step step = await StartAsync(running, from, child, to, target, Walk.NameOf(child.Path)).ConfigureAwait(false);
            if (step == Step.Stop)
            {
                stopped = true;
                break;
            }

            complete &= step == Step.Done;
        }

        // This folder's files end before it does: a move deletes the source after them, and undo sees them first.
        (bool filesStopped, bool filesComplete) = await JoinAsync(running).ConfigureAwait(false);
        if (stopped || filesStopped)
        {
            return Step.Stop;
        }

        complete &= filesComplete;

        if (!move)
        {
            return complete ? Step.Done : Step.NotDone;
        }

        // A move removes the source folder only if every entry left it: anything skipped or failed stays where it was.
        if (!complete || from is not IWritableFileSystemProvider source)
        {
            return Step.NotDone;
        }

        DeleteResult deleted = await source.DeleteAsync(entry.Path, context.Token).ConfigureAwait(false);
        return deleted switch
        {
            Deleted => Journaled(new UndoRemovedDirectory(entry.Path)),
            NotFound => Step.Done,
            NotEmpty notEmpty => Fail(entry.Path, notEmpty),
            Denied denied => Fail(entry.Path, denied),
            Locked locked => Fail(entry.Path, locked),
            Unavailable unavailable => Fail(entry.Path, unavailable),
            Failed failed => Fail(entry.Path, failed),
            Cancelled => Step.Stop,
        };
    }

    /// <summary>Creates the target folder, or merges into an existing one; anything else in the way is a skip.</summary>
    private async ValueTask<Step> PlaceFolderAsync(IFileSystemProvider from, EntrySnapshot entry, IWritableFileSystemProvider to, VfsPath target)
    {
        CreateDirectoryResult created = await to.CreateDirectoryAsync(target, context.Token).ConfigureAwait(false);
        Step? made = created switch
        {
            DirectoryCreated => Journaled(new UndoCreatedDirectory(target)),
            AlreadyExists => null,
            NotFound notFound => Fail(entry.Path, notFound),
            Denied denied => Fail(entry.Path, denied),
            NoSpace noSpace => Fail(entry.Path, noSpace),
            InvalidName invalid => Fail(entry.Path, invalid),
            Unavailable unavailable => Fail(entry.Path, unavailable),
            Failed failed => Fail(entry.Path, failed),
            Cancelled => Step.Stop,
        };
        if (made is { } step)
        {
            if (created.Value is DirectoryCreated
                && await to.StatAsync(target, context.Token).ConfigureAwait(false) is { Value: Found { Entry.Identity: { } identity } })
            {
                _created.Add(identity);
            }

            return step;
        }

        (EntrySnapshot? existing, Step failed2) = await StatTargetAsync(to, target, entry.Path).ConfigureAwait(false);
        if (existing is not { } there)
        {
            return failed2;
        }

        EntrySnapshot incoming = await CompleteAsync(from, entry).ConfigureAwait(false);
        ConflictDecision decision = await context.DecideAsync(there, incoming).ConfigureAwait(false);
        return decision switch
        {
            MergeDirectories => Step.Done,
            SameEntry => await Skipped(entry.Path, SkipReason.SameEntry).ConfigureAwait(false),
            CancelOperation => Step.Stop,
            KindMismatch or OverwriteExisting or SkipIncoming or RenameIncoming or AskUser =>
                await Skipped(entry.Path, SkipReason.KindMismatch).ConfigureAwait(false),
        };
    }

    // ---- files ----

    private async ValueTask<Step> FileAsync(IFileSystemProvider from, EntrySnapshot entry, IWritableFileSystemProvider to, VfsPath folder, string name)
    {
        VfsPath target = VfsPaths.Child(folder, name);
        // One provider can serve many servers: renaming or copying by the provider itself needs one file system.
        bool sameProvider = ReferenceEquals(from, to) && VfsPaths.SameFileSystem(entry.Path, target);
        RenameMode mode = RenameMode.NoReplace;

        if (move && sameProvider)
        {
            (Step step, bool copyInstead, target, mode) = await MoveByRenameAsync(from, entry, to, folder, name, target).ConfigureAwait(false);
            if (!copyInstead)
            {
                return step;
            }
        }

        // Ask before copying the data. The rename into place below re-checks atomically.
        (EntrySnapshot? existing, Step statFailed) = await TargetBeforeCopyAsync(to, target, entry.Path).ConfigureAwait(false);
        if (statFailed != Step.Done)
        {
            return statFailed;
        }

        if (existing is { } there)
        {
            (Step step, bool proceed, target, mode) = await ResolveFileConflictAsync(from, entry, to, folder, name, there).ConfigureAwait(false);
            if (!proceed)
            {
                return step;
            }
        }

        VfsPath temporary = VfsPaths.Child(folder, TemporaryName());
        CopyFileResult copied = sameProvider
            ? await to.CopyFileAsync(entry.Path, temporary, context, context.Token).ConfigureAwait(false)
            : await StreamedCopy.CopyAsync(from, entry.Path, to, temporary, context, context.Token).ConfigureAwait(false);
        Step? notCopied = copied switch
        {
            Copied => null,
            AlreadyExists exists => Fail(entry.Path, exists),
            NotFound notFound => Fail(entry.Path, notFound),
            NotAFile notAFile => Fail(entry.Path, notAFile),
            Denied denied => Fail(entry.Path, denied),
            Locked locked => Fail(entry.Path, locked),
            NoSpace noSpace => Fail(entry.Path, noSpace),
            InvalidName invalid => Fail(entry.Path, invalid),
            Unreadable unreadable => Fail(entry.Path, unreadable),
            Unavailable unavailable => Fail(entry.Path, unavailable),
            Failed failed => Fail(entry.Path, failed),
            Cancelled => Step.Stop,
        };
        if (notCopied is { } stopped)
        {
            return stopped;
        }

        (Step placed, target, mode) = await PlaceFileAsync(from, entry, to, folder, name, temporary, target, mode).ConfigureAwait(false);
        if (placed != Step.Done)
        {
            return placed;
        }

        if (!move)
        {
            await RecordCreatedAsync(to, target, mode).ConfigureAwait(false);
            context.Done();
            return Step.Done;
        }

        // The copy is in place; only now may the source go.
        DeleteResult deleted = from is IWritableFileSystemProvider source
            ? await source.DeleteAsync(entry.Path, CancellationToken.None).ConfigureAwait(false)
            : new Denied(entry.Path);
        return deleted switch
        {
            Deleted or NotFound => MovedFile(target, entry.Path, mode),
            NotEmpty notEmpty => await KeptBothAsync(to, target, mode, entry.Path, notEmpty).ConfigureAwait(false),
            Denied denied => await KeptBothAsync(to, target, mode, entry.Path, denied).ConfigureAwait(false),
            Locked locked => await KeptBothAsync(to, target, mode, entry.Path, locked).ConfigureAwait(false),
            Unavailable unavailable => await KeptBothAsync(to, target, mode, entry.Path, unavailable).ConfigureAwait(false),
            Failed failed => await KeptBothAsync(to, target, mode, entry.Path, failed).ConfigureAwait(false),
            Cancelled => Step.Stop,
        };
    }

    /// <summary>Same-provider move: one rename, resolving conflicts in place. Across volumes, falls back to copying.</summary>
    private async ValueTask<(Step Step, bool CopyInstead, VfsPath Target, RenameMode Mode)> MoveByRenameAsync(
        IFileSystemProvider from,
        EntrySnapshot entry,
        IWritableFileSystemProvider to,
        VfsPath folder,
        string name,
        VfsPath target)
    {
        RenameMode mode = RenameMode.NoReplace;
        for (int attempt = 0; attempt < MaxAlternatives; attempt++)
        {
            RenameResult renamed = await to.RenameAsync(entry.Path, target, mode, context.Token).ConfigureAwait(false);
            Step? ended = renamed switch
            {
                Renamed => MovedByRename(target, entry, mode),
                CrossDevice or AlreadyExists => null,
                NotFound notFound => Fail(entry.Path, notFound),
                Denied denied => Fail(entry.Path, denied),
                Locked locked => Fail(entry.Path, locked),
                InvalidName invalid => Fail(entry.Path, invalid),
                Unavailable unavailable => Fail(entry.Path, unavailable),
                Failed failed => Fail(entry.Path, failed),
                Cancelled => Step.Stop,
            };
            if (ended is { } step)
            {
                return (step, false, target, mode);
            }

            if (renamed.Value is CrossDevice)
            {
                return (Step.Done, true, target, RenameMode.NoReplace);
            }

            // Taken: a conflict like any other.
            (EntrySnapshot? existing, Step statFailed) = await StatTargetOrNoneAsync(to, target, entry.Path).ConfigureAwait(false);
            if (statFailed != Step.Done)
            {
                return (statFailed, false, target, mode);
            }

            if (existing is not { } there)
            {
                continue;   // gone meanwhile: try again
            }

            (Step resolved, bool proceed, target, mode) = await ResolveFileConflictAsync(from, entry, to, folder, name, there).ConfigureAwait(false);
            if (!proceed)
            {
                return (resolved, false, target, mode);
            }
        }

        return (Fail(entry.Path, new AlreadyExists(target)), false, target, mode);
    }

    /// <summary>
    /// Renames the temporary copy into place. Without replace, a file that appeared meanwhile is a conflict like any
    /// other; whatever the answer, the temporary never stays behind.
    /// </summary>
    private async ValueTask<(Step Step, VfsPath Target, RenameMode Mode)> PlaceFileAsync(
        IFileSystemProvider from,
        EntrySnapshot entry,
        IWritableFileSystemProvider to,
        VfsPath folder,
        string name,
        VfsPath temporary,
        VfsPath target,
        RenameMode mode)
    {
        for (int attempt = 0; attempt < MaxAlternatives; attempt++)
        {
            RenameResult renamed = await to.RenameAsync(temporary, target, mode, CancellationToken.None).ConfigureAwait(false);
            (bool placed, ItemError error) = renamed switch
            {
                Renamed => (true, default(ItemError)),
                AlreadyExists exists => (false, exists),
                NotFound notFound => (false, notFound),
                CrossDevice => (false, new Failed(target, 18)),
                Denied denied => (false, denied),
                Locked locked => (false, locked),
                InvalidName invalid => (false, invalid),
                Unavailable unavailable => (false, unavailable),
                Failed failed => (false, failed),
                Cancelled => (false, new Failed(target, 89)),   // never: the rename runs with CancellationToken.None
            };
            if (placed)
            {
                return (Step.Done, target, mode);
            }

            if (renamed.Value is not AlreadyExists)
            {
                return (await DiscardAndFailAsync(to, temporary, entry.Path, error).ConfigureAwait(false), target, mode);
            }

            // Taken meanwhile: a conflict like any other. Whatever the answer, the temporary never stays behind.
            (EntrySnapshot? existing, Step statFailed) = await StatTargetOrNoneAsync(to, target, entry.Path).ConfigureAwait(false);
            if (statFailed != Step.Done)
            {
                await DiscardAsync(to, temporary).ConfigureAwait(false);
                return (statFailed, target, mode);
            }

            if (existing is not { } there)
            {
                continue;
            }

            (Step step, bool proceed, target, mode) = await ResolveFileConflictAsync(from, entry, to, folder, name, there).ConfigureAwait(false);
            if (!proceed)
            {
                await DiscardAsync(to, temporary).ConfigureAwait(false);
                return (step, target, mode);
            }
        }

        return (await DiscardAndFailAsync(to, temporary, entry.Path, new AlreadyExists(target)).ConfigureAwait(false), target, mode);
    }

    /// <summary>
    /// Turns a conflict into where to write and how. <c>Proceed</c> false means the entry is finished (skipped,
    /// refused) or the operation stops; the step says which.
    /// </summary>
    private async ValueTask<(Step Step, bool Proceed, VfsPath Target, RenameMode Mode)> ResolveFileConflictAsync(
        IFileSystemProvider from,
        EntrySnapshot entry,
        IWritableFileSystemProvider to,
        VfsPath folder,
        string name,
        EntrySnapshot existing)
    {
        EntrySnapshot incoming = await CompleteAsync(from, entry).ConfigureAwait(false);
        ConflictDecision decision = await context.DecideAsync(existing, incoming).ConfigureAwait(false);
        return decision switch
        {
            OverwriteExisting => (Step.Done, true, existing.Path, RenameMode.Replace),
            RenameIncoming => (Step.Done, true, await FreeNameAsync(to, folder, name).ConfigureAwait(false), RenameMode.NoReplace),
            SkipIncoming => (Skip(entry.Path, SkipReason.ConflictSkipped), false, existing.Path, RenameMode.NoReplace),
            SameEntry => (Skip(entry.Path, SkipReason.SameEntry), false, existing.Path, RenameMode.NoReplace),
            KindMismatch or MergeDirectories or AskUser => (Skip(entry.Path, SkipReason.KindMismatch), false, existing.Path, RenameMode.NoReplace),
            CancelOperation => (Step.Stop, false, existing.Path, RenameMode.NoReplace),
        };
    }

    // ---- helpers ----

    /// <summary>
    /// Climbs the target's real path: spelled through a link, its ancestors would be the link's and not those of the
    /// folder it reaches, and a copy into a link pointing inside the source would go unnoticed.
    /// </summary>
    private async ValueTask<HashSet<EntryIdentity>> LineageAsync(IWritableFileSystemProvider provider, VfsPath folder)
    {
        HashSet<EntryIdentity> lineage = [];
        ResolveResult resolved = await provider.ResolveAsync(folder, context.Token).ConfigureAwait(false);
        VfsPath current = resolved.Value is Resolved real ? real.Path : folder;
        while (true)
        {
            StatResult stat = await provider.StatAsync(current, context.Token).ConfigureAwait(false);
            if (stat.Value is Found { Entry.Identity: { } identity })
            {
                lineage.Add(identity);
            }

            if (!VfsPaths.TryGetParent(current, out VfsPath parent, out _))
            {
                return lineage;
            }

            current = parent;
        }
    }

    /// <summary>A listing snapshot lacks identity and permission bits; a conflict needs them.</summary>
    private async ValueTask<EntrySnapshot> CompleteAsync(IFileSystemProvider from, EntrySnapshot entry)
    {
        if (entry.Identity is not null)
        {
            return entry;
        }

        StatResult stat = await from.StatAsync(entry.Path, context.Token).ConfigureAwait(false);
        return stat.Value is Found found ? found.Entry : entry;
    }

    /// <summary>
    /// The check before copying, only advisory: the rename into place, which never replaces, is what decides. A name
    /// that leads nowhere is the usual case, answered by resolving it, which every provider does cheaply; a remote
    /// one would pay a listing of the folder for the full entry of a missing name (docs/adr/0023 §6). A link to
    /// nothing also leads nowhere: it is met at the rename instead, after the data is copied.
    /// </summary>
    private async ValueTask<(EntrySnapshot? Existing, Step Step)> TargetBeforeCopyAsync(IWritableFileSystemProvider to, VfsPath target, VfsPath source)
    {
        ResolveResult resolved = await to.ResolveAsync(target, context.Token).ConfigureAwait(false);
        return resolved.Value is NotFound ? (null, Step.Done) : await StatTargetOrNoneAsync(to, target, source).ConfigureAwait(false);
    }

    /// <summary>What is at the target, or null if nothing is. <c>Step</c> is not Done when the stat itself failed.</summary>
    private async ValueTask<(EntrySnapshot? Existing, Step Step)> StatTargetOrNoneAsync(IFileSystemProvider to, VfsPath target, VfsPath source)
    {
        StatResult stat = await to.StatAsync(target, context.Token).ConfigureAwait(false);
        return stat switch
        {
            Found found => (found.Entry, Step.Done),
            NotFound => (null, Step.Done),
            Denied denied => (null, Fail(source, denied)),
            Unreadable unreadable => (null, Fail(source, unreadable)),
            Unavailable unavailable => (null, Fail(source, unavailable)),
            Failed failed => (null, Fail(source, failed)),
            Cancelled => (null, Step.Stop),
        };
    }

    private async ValueTask<(EntrySnapshot? Existing, Step Step)> StatTargetAsync(IFileSystemProvider to, VfsPath target, VfsPath source)
    {
        (EntrySnapshot? existing, Step step) = await StatTargetOrNoneAsync(to, target, source).ConfigureAwait(false);
        return existing is null && step == Step.Done ? (null, Fail(source, new NotFound(target))) : (existing, step);
    }

    private async ValueTask<VfsPath> FreeNameAsync(IFileSystemProvider to, VfsPath folder, string name)
    {
        for (int attempt = 2; attempt < MaxAlternatives; attempt++)
        {
            VfsPath candidate = VfsPaths.Child(folder, ConflictNames.Alternative(name, attempt));
            StatResult stat = await to.StatAsync(candidate, context.Token).ConfigureAwait(false);
            if (stat.Value is not Found)
            {
                return candidate;   // free, or unknowable: the no-replace rename into place decides
            }
        }

        return VfsPaths.Child(folder, ConflictNames.Alternative(name, MaxAlternatives));
    }

    private async ValueTask RecordCreatedAsync(IFileSystemProvider to, VfsPath target, RenameMode mode)
    {
        if (mode == RenameMode.Replace)
        {
            context.RecordLost(new NotUndoable(target, NotUndoableReason.Overwritten));
            return;
        }

        StatResult stat = await to.StatAsync(target, CancellationToken.None).ConfigureAwait(false);
        if (stat.Value is Found found)
        {
            context.Record(new UndoCreatedFile(found.Entry));
        }
    }

    /// <summary>A move whose source could not be deleted: the copy stays (undo removes it), the source stays too.</summary>
    private async ValueTask<Step> KeptBothAsync(IFileSystemProvider to, VfsPath target, RenameMode mode, VfsPath source, ItemError error)
    {
        await RecordCreatedAsync(to, target, mode).ConfigureAwait(false);
        return Fail(source, error);
    }

    private async ValueTask<Step> DiscardAndFailAsync(IWritableFileSystemProvider to, VfsPath temporary, VfsPath source, ItemError error)
    {
        await DiscardAsync(to, temporary).ConfigureAwait(false);
        return Fail(source, error);
    }

    private static async ValueTask DiscardAsync(IWritableFileSystemProvider to, VfsPath temporary) =>
        await to.DeleteAsync(temporary, CancellationToken.None).ConfigureAwait(false);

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

    private Step Skip(VfsPath path, SkipReason reason)
    {
        context.Skip(path, reason);
        return Step.NotDone;
    }

    private ValueTask<Step> Skipped(VfsPath path, SkipReason reason) => ValueTask.FromResult(Skip(path, reason));

    private Step Journaled(UndoStep step)
    {
        context.Record(step);
        return Step.Done;
    }

    /// <summary>A folder moved with one rename: its content went with it.</summary>
    private Step Moved(VfsPath target, VfsPath source)
    {
        context.Record(new UndoMove(target, source));
        context.Done();
        return Step.Done;
    }

    private Step MovedByRename(VfsPath target, EntrySnapshot entry, RenameMode mode)
    {
        context.Advance(entry.Size);
        return MovedFile(target, entry.Path, mode);
    }

    private Step MovedFile(VfsPath target, VfsPath source, RenameMode mode)
    {
        if (mode == RenameMode.Replace)
        {
            context.RecordLost(new NotUndoable(target, NotUndoableReason.Overwritten));
        }

        return Moved(target, source);
    }

    /// <summary>Hidden on Unix, short whatever the name it stands for, and unique per file.</summary>
    internal static string TemporaryName() =>
        string.Create(CultureInfo.InvariantCulture, $".tekium-{Guid.NewGuid():N}.part");
}
