using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Modules;

namespace Tekium.Commander.Operations;

/// <summary>Runs one request to the end and reports what it did. Expected I/O results never throw (invariant 3).</summary>
internal static class OperationRunner
{
    /// <param name="request">What to do.</param>
    /// <param name="catalog">The file systems it reaches.</param>
    /// <param name="observer">Hears progress and answers conflicts.</param>
    /// <param name="time">Paces progress reports.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <param name="transferWidth">Files a copy or move handles at once; by default, what its providers allow.</param>
    /// <returns>What the operation did.</returns>
    public static async Task<OperationReport> RunAsync(
        OperationRequest request,
        ModuleCatalog catalog,
        IOperationObserver observer,
        TimeProvider time,
        CancellationToken cancellationToken,
        int? transferWidth = null)
    {
        using var context = new OperationContext(catalog, observer, time, cancellationToken);
        using var transfer = new TransferWalker(context, move: request is MoveRequest, transferWidth);
        await (request switch
        {
            CopyRequest copy => transfer.RunAsync(copy.Sources, copy.TargetDirectory),
            MoveRequest moving => transfer.RunAsync(moving.Sources, moving.TargetDirectory),
            DeleteRequest delete => new DeleteWalker(context, delete.Permanent).RunAsync(delete.Items),
            CreateDirectoryRequest folder => CreateDirectoryAsync(context, folder),
            RenameRequest rename => RenameAsync(context, rename),
            UndoRequest undo => new UndoPlayer(context).RunAsync(undo.Journal),
            PackRequest pack => new PackWalker(context, catalog).RunAsync(pack.Sources, pack.Archive, pack.Exclude),
            UnpackRequest unpack => UnpackAsync(context, catalog, transfer, unpack),
            TestRequest test => new TestWalker(context, catalog).RunAsync(test.Archives),
            CompareRequest compare => new CompareWalker(context).RunAsync(compare.Left, compare.Right),
            CompareFoldersRequest folders => new CompareFoldersWalker(context).RunAsync(folders.Pairs, folders.Bytes),
        }).ConfigureAwait(false);
        return context.Report;
    }

    /// <summary>
    /// A copy whose sources are archives' roots (docs/adr/0042 §2): each root under the archive's name without its
    /// suffix, or its children straight into the target.
    /// </summary>
    private static async Task UnpackAsync(OperationContext context, ModuleCatalog catalog, TransferWalker transfer, UnpackRequest request)
    {
        List<VfsPath> sources = [];
        List<string> names = [];
        foreach (VfsPath archive in request.Archives)
        {
            string name = Walk.NameOf(archive);
            if (!catalog.TryGetArchiveScheme(name, out string? scheme) || !context.TryProvider(VfsPath.Inside(archive, scheme), out IFileSystemProvider? provider))
            {
                context.Fail(archive, new Unreadable(archive, UnreadableReason.Unsupported));
                continue;
            }

            VfsPath root = VfsPath.Inside(archive, scheme);
            if (request.FolderPerArchive)
            {
                sources.Add(root);
                names.Add(catalog.ArchiveStem(name));
                continue;
            }

            (List<EntrySnapshot>? children, ItemError error, bool cancelled) = await Walk.ChildrenAsync(provider, root, context.Token).ConfigureAwait(false);
            if (cancelled)
            {
                context.Finish(OperationEnd.Cancelled);
                return;
            }

            if (children is null)
            {
                context.Fail(archive, error);
                continue;
            }

            foreach (EntrySnapshot child in children)
            {
                sources.Add(child.Path);
                names.Add(Walk.NameOf(child.Path));
            }
        }

        await transfer.RunAsync(sources, request.TargetDirectory, names).ConfigureAwait(false);
    }

    /// <summary>
    /// Shift+F6 (docs/adr/0053). Undone as a move back, by the same no-replace rename. A provider that answers
    /// <see cref="CrossDevice"/> failed: a new name in the same folder is never worth copying everything for.
    /// </summary>
    private static async Task RenameAsync(OperationContext context, RenameRequest request)
    {
        if (!context.TryProvider(request.Source, out IFileSystemProvider? provider) || provider is not IWritableFileSystemProvider writable)
        {
            context.Fail(request.Source, new NotWritable(request.Source));
            context.Finish(OperationEnd.Completed);
            return;
        }

        RenameResult renamed = await writable.RenameAsync(request.Source, request.Target, RenameMode.NoReplace, context.Token).ConfigureAwait(false);
        ItemError? error = renamed switch
        {
            Renamed => null,
            AlreadyExists exists => exists,
            NotFound notFound => notFound,
            CrossDevice => new Failed(request.Source, CrossDeviceCode),
            Denied denied => denied,
            Locked locked => locked,
            InvalidName invalid => invalid,
            Unavailable unavailable => unavailable,
            Failed failed => failed,
            Cancelled => null,
        };
        if (error is { } failure)
        {
            context.Fail(request.Source, failure);
        }
        else if (renamed.Value is Renamed)
        {
            context.Record(new UndoMove(request.Target, request.Source));
            context.Done();
        }

        context.Finish(renamed.Value is Cancelled ? OperationEnd.Cancelled : OperationEnd.Completed);
    }

    /// <summary>EXDEV, as the report shows a failure's system code: the provider could not rename within itself.</summary>
    private const int CrossDeviceCode = 18;

    private static async Task CreateDirectoryAsync(OperationContext context, CreateDirectoryRequest request)
    {
        if (!context.TryProvider(request.Path, out IFileSystemProvider? provider) || provider is not IWritableFileSystemProvider writable)
        {
            context.Fail(request.Path, new NotWritable(request.Path));
            context.Finish(OperationEnd.Completed);
            return;
        }

        CreateDirectoryResult created = await writable.CreateDirectoryAsync(request.Path, context.Token).ConfigureAwait(false);
        ItemError? error = created switch
        {
            DirectoryCreated => null,
            AlreadyExists exists => exists,
            NotFound notFound => notFound,
            Denied denied => denied,
            NoSpace noSpace => noSpace,
            InvalidName invalid => invalid,
            Unavailable unavailable => unavailable,
            Failed failed => failed,
            Cancelled => null,
        };
        if (error is { } failure)
        {
            context.Fail(request.Path, failure);
        }
        else if (created.Value is DirectoryCreated)
        {
            context.Record(new UndoCreatedDirectory(request.Path));
            context.Done();
        }

        context.Finish(created.Value is Cancelled ? OperationEnd.Cancelled : OperationEnd.Completed);
    }
}
