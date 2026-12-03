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
    /// <param name="transferWidth">Files a copy or move handles at once.</param>
    /// <returns>What the operation did.</returns>
    public static async Task<OperationReport> RunAsync(
        OperationRequest request,
        ModuleCatalog catalog,
        IOperationObserver observer,
        TimeProvider time,
        CancellationToken cancellationToken,
        int transferWidth = 1)
    {
        // How many files at once (docs/adr/0024): 1 until providers declare what they tolerate and gain (step 2).
        using var context = new OperationContext(catalog, observer, time, cancellationToken);
        using var transfer = new TransferWalker(context, move: request is MoveRequest, transferWidth);
        await (request switch
        {
            CopyRequest copy => transfer.RunAsync(copy.Sources, copy.TargetDirectory),
            MoveRequest moving => transfer.RunAsync(moving.Sources, moving.TargetDirectory),
            DeleteRequest delete => new DeleteWalker(context, delete.Permanent).RunAsync(delete.Items),
            CreateDirectoryRequest folder => CreateDirectoryAsync(context, folder),
            UndoRequest undo => new UndoPlayer(context).RunAsync(undo.Journal),
        }).ConfigureAwait(false);
        return context.Report;
    }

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
