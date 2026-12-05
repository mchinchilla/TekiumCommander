using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Packing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Packing;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Transfers;

namespace Tekium.Commander.Operations;

/// <summary>
/// Packs entries into a new archive (docs/adr/0042 §1). The archive is written under a temporary name beside its place
/// and renamed into it once complete, as a copied file is: nothing is ever left half-written under its real name. One
/// file at a time, in walk order: an archive is one stream.
/// <para>
/// A file that cannot be opened is reported and left out; the archive goes on. Once a file's header is written there
/// is no leaving it out: a read that fails, or a file that changed size, abandons the archive, as does a write that
/// fails. Links are not packed yet, and reported. The archive itself, met inside a folder being packed, is left out
/// silently: it is this operation's own file, not one of the user's. So is the macOS metadata the request excludes
/// (docs/adr/0047): the user asked for it to stay out, and it is not counted either.
/// </para>
/// </summary>
internal sealed class PackWalker(OperationContext context, ModuleCatalog catalog)
{
    private const int MaxAlternatives = 10_000;

    private VfsPath _archive;
    private VfsPath _temporary;
    private PackExclusions _exclude;

    /// <summary>
    /// The archive being written and the one it replaces, by identity: met inside a folder being packed, they are left
    /// out without a word. A path can name them in another spelling (case on macOS and Windows, a link).
    /// </summary>
    private readonly HashSet<EntryIdentity> _ownFiles = [];

    private enum Added
    {
        /// <summary>In the archive, or left out and reported: the archive goes on.</summary>
        Continue,

        /// <summary>The archive cannot be completed; the failure is reported.</summary>
        Broken,

        /// <summary>Cancelled.</summary>
        Stop,
    }

    public async Task RunAsync(IReadOnlyList<VfsPath> sources, VfsPath archive, PackExclusions exclude)
    {
        _exclude = exclude;
        if (!VfsPaths.TryGetParent(archive, out VfsPath folder, out string? name) || name is null
            || !context.TryProvider(archive, out IFileSystemProvider? target) || target is not IWritableFileSystemProvider writable)
        {
            context.Fail(archive, new NotWritable(archive));
            context.Finish(OperationEnd.Completed);
            return;
        }

        if (!catalog.TryGetPacker(name, out IArchivePacker? packer))
        {
            context.Fail(archive, new Unreadable(archive, UnreadableReason.Unsupported));
            context.Finish(OperationEnd.Completed);
            return;
        }

        List<(IFileSystemProvider Provider, EntrySnapshot Entry)>? roots = await ResolveAsync(sources).ConfigureAwait(false);
        if (roots is null)
        {
            context.Finish(OperationEnd.Cancelled);
            return;
        }

        context.BeginScan();
        foreach ((IFileSystemProvider provider, EntrySnapshot entry) in roots)
        {
            await Walk.CountAsync(provider, entry, context, _exclude).ConfigureAwait(false);
        }

        context.EndScan();
        if (roots.Count == 0)
        {
            context.Finish(OperationEnd.Completed);
            return;
        }

        (bool proceed, bool stopped, _archive, RenameMode mode) = await PlaceAsync(writable, folder, name, archive).ConfigureAwait(false);
        if (!proceed)
        {
            context.Finish(stopped ? OperationEnd.Cancelled : OperationEnd.Completed);
            return;
        }

        _temporary = VfsPaths.Child(folder, TransferWalker.TemporaryName());
        CreateFileResult created = await writable.CreateFileAsync(_temporary, context.Token).ConfigureAwait(false);
        (IWriteHandle? output, ItemError notCreated) = created switch
        {
            FileCreated file => (file.Handle, default(ItemError)),
            AlreadyExists exists => ((IWriteHandle?)null, (ItemError)exists),
            NotFound notFound => (null, notFound),
            Denied denied => (null, denied),
            Locked locked => (null, locked),
            NoSpace noSpace => (null, noSpace),
            InvalidName invalid => (null, invalid),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled => (null, default),
        };
        if (output is null)
        {
            if (created.Value is not Cancelled)
            {
                context.Fail(_archive, notCreated);
            }

            context.Finish(created.Value is Cancelled ? OperationEnd.Cancelled : OperationEnd.Completed);
            return;
        }

        if (await writable.StatAsync(_temporary, context.Token).ConfigureAwait(false) is { Value: Found { Entry.Identity: { } identity } })
        {
            _ownFiles.Add(identity);
        }

        Added outcome = await WriteAsync(packer, output, roots).ConfigureAwait(false);
        if (outcome != Added.Continue)
        {
            // Not cancellable: the partial archive must not survive the cancellation that caused it.
            await writable.DeleteAsync(_temporary, CancellationToken.None).ConfigureAwait(false);
            context.Finish(outcome == Added.Stop ? OperationEnd.Cancelled : OperationEnd.Completed);
            return;
        }

        RenameResult renamed = await writable.RenameAsync(_temporary, _archive, mode, CancellationToken.None).ConfigureAwait(false);
        ItemError? notPlaced = renamed switch
        {
            Renamed => null,
            AlreadyExists exists => exists,   // taken meanwhile: never replaced unasked
            NotFound notFound => notFound,
            CrossDevice => new Failed(_archive, 18),
            Denied denied => denied,
            Locked locked => locked,
            InvalidName invalid => invalid,
            Unavailable unavailable => unavailable,
            Failed failed => failed,
            Cancelled => new Failed(_archive, 89),   // never: the rename runs with CancellationToken.None
        };
        if (notPlaced is { } error)
        {
            await writable.DeleteAsync(_temporary, CancellationToken.None).ConfigureAwait(false);
            context.Fail(_archive, error);
            context.Finish(OperationEnd.Completed);
            return;
        }

        if (mode == RenameMode.Replace)
        {
            context.RecordLost(new NotUndoable(_archive, NotUndoableReason.Overwritten));
        }
        else if (await writable.StatAsync(_archive, CancellationToken.None).ConfigureAwait(false) is { Value: Found found })
        {
            context.Record(new UndoCreatedFile(found.Entry));
        }

        context.Finish(OperationEnd.Completed);
    }

    /// <summary>Writes the whole archive into <paramref name="output"/>, and completes it if nothing broke.</summary>
    private async ValueTask<Added> WriteAsync(IArchivePacker packer, IWriteHandle output, List<(IFileSystemProvider Provider, EntrySnapshot Entry)> roots)
    {
        await using (output.ConfigureAwait(false))
        {
            Added outcome = Added.Continue;
            IArchiveWriter writer = packer.Create(output);
            await using (writer.ConfigureAwait(false))
            {
                foreach ((IFileSystemProvider provider, EntrySnapshot entry) in roots)
                {
                    outcome = context.Token.IsCancellationRequested
                        ? Added.Stop
                        : await AddAsync(writer, provider, entry, Walk.NameOf(entry.Path)).ConfigureAwait(false);
                    if (outcome != Added.Continue)
                    {
                        return outcome;
                    }
                }

                outcome = Outcome(await writer.FinishAsync(context.Token).ConfigureAwait(false), _archive);
            }

            if (outcome != Added.Continue)
            {
                return outcome;
            }

            var stamp = new EntrySnapshot(_archive, FileEntryKind.File, FileEntryAttributes.None, 0, context.UtcNowTicks, null, null);
            CommitResult committed = await output.CommitAsync(stamp, context.Token).ConfigureAwait(false);
            return committed switch
            {
                Committed => Added.Continue,
                NoSpace noSpace => Broken(_archive, noSpace),
                Unavailable unavailable => Broken(_archive, unavailable),
                Failed failed => Broken(_archive, failed),
                Cancelled => Added.Stop,
            };
        }
    }

    private async ValueTask<Added> AddAsync(IArchiveWriter writer, IFileSystemProvider provider, EntrySnapshot entry, string name)
    {
        if (_exclude.Any && _exclude.Excludes(Walk.NameOf(entry.Path), entry.Kind))
        {
            return Added.Continue;   // metadata the user keeps out: neither packed nor reported
        }

        context.Begin(entry.Path);
        if (entry.Path == _archive || entry.Path == _temporary)
        {
            return Added.Continue;   // this operation's own file
        }

        return entry.Kind switch
        {
            FileEntryKind.File => await FileAsync(writer, provider, entry, name).ConfigureAwait(false),
            FileEntryKind.Directory => await FolderAsync(writer, provider, entry, name).ConfigureAwait(false),
            _ => Left(entry.Path),
        };
    }

    private async ValueTask<Added> FolderAsync(IArchiveWriter writer, IFileSystemProvider provider, EntrySnapshot entry, string name)
    {
        Added added = Outcome(await writer.AddDirectoryAsync(new PackEntry(name, 0, entry.LastWriteUtcTicks, entry.UnixMode), context.Token).ConfigureAwait(false), entry.Path);
        if (added != Added.Continue)
        {
            return added;
        }

        (List<EntrySnapshot>? children, ItemError error, bool cancelled) = await Walk.ChildrenAsync(provider, entry.Path, context.Token).ConfigureAwait(false);
        if (cancelled)
        {
            return Added.Stop;
        }

        if (children is null)
        {
            context.Fail(entry.Path, error);   // the folder is in, empty: what could be read of it
            return Added.Continue;
        }

        foreach (EntrySnapshot child in children)
        {
            if (context.Token.IsCancellationRequested)
            {
                return Added.Stop;
            }

            added = await AddAsync(writer, provider, child, name + "/" + Walk.NameOf(child.Path)).ConfigureAwait(false);
            if (added != Added.Continue)
            {
                return added;
            }
        }

        return Added.Continue;
    }

    private async ValueTask<Added> FileAsync(IArchiveWriter writer, IFileSystemProvider provider, EntrySnapshot entry, string name)
    {
        // A listing has no permission bits, and its size may be old: the stat gives both as they are now.
        StatResult stat = await provider.StatAsync(entry.Path, context.Token).ConfigureAwait(false);
        if (stat.Value is Found { Entry: var fresh })
        {
            entry = fresh;
        }
        else if (stat.Value is Cancelled)
        {
            return Added.Stop;
        }

        if (entry.Kind != FileEntryKind.File)
        {
            return Left(entry.Path);   // a file listed through a link: the stat says what it is
        }

        if (entry.Identity is { } identity && _ownFiles.Contains(identity))
        {
            return Added.Continue;   // the archive, or the one it replaces, under another spelling
        }

        // Opened before anything of it is written: one that cannot be read is left out and the archive goes on.
        OpenReadResult open = await provider.OpenReadAsync(entry.Path, context.Token).ConfigureAwait(false);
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
                return Added.Stop;
            }

            context.Fail(entry.Path, notOpened);
            return Added.Continue;
        }

        var content = new ProgressReadHandle(handle, context);
        await using (content.ConfigureAwait(false))
        {
            PackResult packed = await writer.AddFileAsync(new PackEntry(name, entry.Size, entry.LastWriteUtcTicks, entry.UnixMode), content, context.Token).ConfigureAwait(false);
            Added added = Outcome(packed, entry.Path);
            if (added == Added.Continue)
            {
                context.Done();
            }

            return added;
        }
    }

    /// <summary>What a writer's step means for the walk. Any failure leaves the archive incomplete.</summary>
    private Added Outcome(PackResult result, VfsPath path) => result switch
    {
        Packed => Added.Continue,
        ContentNotRead notRead => notRead.Result switch
        {
            BytesRead => Broken(path, new Failed(path, 5)),   // never: a read that returned bytes is no failure
            Unreadable unreadable => Broken(path, unreadable),
            Unavailable unavailable => Broken(path, unavailable),
            Failed failed => Broken(path, failed),
            Cancelled => Added.Stop,
        },
        OutputNotWritten notWritten => notWritten.Result switch
        {
            Written => Broken(_archive, new Failed(_archive, 5)),   // never: a write that completed is no failure
            NoSpace noSpace => Broken(_archive, noSpace),
            Unavailable unavailable => Broken(_archive, unavailable),
            Failed failed => Broken(_archive, failed),
            Cancelled => Added.Stop,
        },
        ContentChanged => Broken(path, new ChangedWhilePacked(path)),
        Cancelled => Added.Stop,
    };

    private Added Broken(VfsPath path, ItemError error)
    {
        context.Fail(path, error);
        return Added.Broken;
    }

    private Added Left(VfsPath path)
    {
        context.Skip(path, SkipReason.Link);
        return Added.Continue;
    }

    /// <summary>Where the archive goes: its name, or another the user picked; or nowhere.</summary>
    private async ValueTask<(bool Proceed, bool Stopped, VfsPath Archive, RenameMode Mode)> PlaceAsync(
        IWritableFileSystemProvider to,
        VfsPath folder,
        string name,
        VfsPath archive)
    {
        StatResult stat = await to.StatAsync(archive, context.Token).ConfigureAwait(false);
        (EntrySnapshot? existing, ItemError error) = stat switch
        {
            Found found => ((EntrySnapshot?)found.Entry, default(ItemError)),
            NotFound => ((EntrySnapshot?)null, default(ItemError)),
            Denied denied => (null, (ItemError)denied),
            Unreadable unreadable => (null, unreadable),
            Unavailable unavailable => (null, unavailable),
            Failed failed => (null, failed),
            Cancelled => (null, default),
        };
        if (stat.Value is Cancelled)
        {
            return (false, true, archive, RenameMode.NoReplace);
        }

        if (existing is not { } there)
        {
            if (stat.Value is not NotFound)
            {
                context.Fail(archive, error);
                return (false, false, archive, RenameMode.NoReplace);
            }

            return (true, false, archive, RenameMode.NoReplace);
        }

        if (there.Identity is { } identity)
        {
            _ownFiles.Add(identity);   // if it is replaced, it must not go into its replacement
        }

        var incoming = new EntrySnapshot(archive, FileEntryKind.File, FileEntryAttributes.None, 0, context.UtcNowTicks, null, null);
        ConflictDecision decision = await context.DecideAsync(there, incoming).ConfigureAwait(false);
        return decision switch
        {
            OverwriteExisting => (true, false, archive, RenameMode.Replace),
            RenameIncoming => (true, false, await FreeNameAsync(to, folder, name).ConfigureAwait(false), RenameMode.NoReplace),
            SkipIncoming => NotPlaced(archive, SkipReason.ConflictSkipped),
            CancelOperation => (false, true, archive, RenameMode.NoReplace),
            SameEntry or KindMismatch or MergeDirectories or AskUser => NotPlaced(archive, SkipReason.KindMismatch),
        };
    }

    private (bool Proceed, bool Stopped, VfsPath Archive, RenameMode Mode) NotPlaced(VfsPath archive, SkipReason reason)
    {
        context.Skip(archive, reason);
        return (false, false, archive, RenameMode.NoReplace);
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

    /// <returns>The sources that exist, or null when cancelled.</returns>
    private async Task<List<(IFileSystemProvider, EntrySnapshot)>?> ResolveAsync(IReadOnlyList<VfsPath> sources)
    {
        List<(IFileSystemProvider, EntrySnapshot)> roots = [];
        foreach (VfsPath source in sources)
        {
            if (!context.TryProvider(source, out IFileSystemProvider? provider))
            {
                context.Fail(source, new NotFound(source));
                continue;
            }

            StatResult stat = await provider.StatAsync(source, context.Token).ConfigureAwait(false);
            ItemError? error = stat switch
            {
                Found found => Root(roots, provider, found.Entry),
                NotFound notFound => notFound,
                Denied denied => denied,
                Unreadable unreadable => unreadable,
                Unavailable unavailable => unavailable,
                Failed failed => failed,
                Cancelled => null,
            };
            if (stat.Value is Cancelled)
            {
                return null;
            }

            if (error is { } failure)
            {
                context.Fail(source, failure);
            }
        }

        return roots;
    }

    private ItemError? Root(List<(IFileSystemProvider, EntrySnapshot)> roots, IFileSystemProvider provider, EntrySnapshot entry)
    {
        if (_exclude.Any && _exclude.Excludes(Walk.NameOf(entry.Path), entry.Kind))
        {
            return null;   // only metadata selected: with nothing else, no archive is made
        }

        roots.Add((provider, entry));
        return null;
    }
}
