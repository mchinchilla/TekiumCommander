using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Watching;
using Tekium.Commander.FileSystem.Files;
using Tekium.Commander.FileSystem.Reading;
using Tekium.Commander.FileSystem.Watching;

namespace Tekium.Commander.FileSystem;

/// <summary>
/// The <c>file</c> scheme. Listing runs on the pool (the panel calls it from the UI thread); single-entry operations
/// block the caller, which is the operations engine, itself on the pool (docs/adr/0013).
/// </summary>
internal sealed class LocalFileSystemProvider(
    IDirectoryReader reader,
    IDirectoryReader? names = null,
    ILocalFiles? files = null,
    Func<ILocalFiles, ILocalTrash>? trash = null)
    : ITrashFileSystemProvider, IWatchableFileSystemProvider
{
    private readonly ILocalFiles _files = files ?? LocalFiles.ForCurrentOs();
    private ILocalTrash? _trash;
    private readonly Func<ILocalFiles, ILocalTrash> _makeTrash = trash ?? LocalTrash.ForCurrentOs;

    private ILocalTrash Trash => _trash ??= _makeTrash(_files);

    public string Scheme => VfsPath.LocalScheme;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>Stateless system calls on any thread. Gains nothing: a local copy stays one file at a time.</summary>
    public int MaxConcurrentTransfers => 16;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) => ReadAsync(reader, path, cancellationToken);

    public ValueTask<ListResult> ListNamesAsync(VfsPath path, CancellationToken cancellationToken) =>
        ReadAsync(names ?? reader, path, cancellationToken);

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Local(path) && cancellationToken.IsCancellationRequested ? new Cancelled() : _files.Stat(path));

    public ValueTask<ResolveResult> ResolveAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Local(path) && cancellationToken.IsCancellationRequested ? new Cancelled() : _files.Resolve(path));

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Local(path) && cancellationToken.IsCancellationRequested ? new Cancelled() : _files.OpenRead(path));

    public ValueTask<CreateFileResult> CreateFileAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Local(path) && cancellationToken.IsCancellationRequested ? new Cancelled() : _files.CreateFile(path));

    public ValueTask<CreateDirectoryResult> CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Local(path) && cancellationToken.IsCancellationRequested ? new Cancelled() : _files.CreateDirectory(path));

    public ValueTask<RenameResult> RenameAsync(VfsPath source, VfsPath target, RenameMode mode, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Local(source) && Local(target) && cancellationToken.IsCancellationRequested ? new Cancelled() : _files.Rename(source, target, mode));

    public ValueTask<DeleteResult> DeleteAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Local(path) && cancellationToken.IsCancellationRequested ? new Cancelled() : _files.Delete(path));

    public ValueTask<TrashResult> TrashAsync(VfsPath path, CancellationToken cancellationToken) =>
        Local(path) ? Trash.TrashAsync(path, cancellationToken) : default;

    public ValueTask<RestoreResult> RestoreAsync(TrashedEntry entry, CancellationToken cancellationToken) =>
        Local(entry.Original) ? Trash.RestoreAsync(entry, cancellationToken) : default;

    /// <summary>Follows a folder a panel shows (docs/adr/0054).</summary>
    public WatchResult Watch(VfsPath directory, Action changed)
    {
        Local(directory);
        ArgumentNullException.ThrowIfNull(changed);
        return LocalDirectoryWatch.Start(directory, changed);
    }

    /// <summary>A path of another scheme reaching this provider is a routing bug, not an I/O result.</summary>
    private static bool Local(VfsPath path) =>
        string.Equals(path.Scheme, VfsPath.LocalScheme, StringComparison.OrdinalIgnoreCase)
            ? true
            : throw new ArgumentException($"Scheme '{path.Scheme}' is not served by the local provider.", nameof(path));

    private static async ValueTask<ListResult> ReadAsync(IDirectoryReader reader, VfsPath path, CancellationToken cancellationToken)
    {
        Local(path);
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        // Directory reads are blocking syscalls: run them off the caller's thread, once per listing.
        return await Task.Run(() => reader.Read(path, cancellationToken), CancellationToken.None).ConfigureAwait(false);
    }
}
