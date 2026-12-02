using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Operations.Tests;

/// <summary>A writable provider without a trash, over a memory file system (scheme "plain").</summary>
internal sealed class NoTrashProvider(MemoryFileSystem inner) : IWritableFileSystemProvider
{
    public string Scheme => "plain";

    public FileSystemCapabilities Capabilities => inner.Capabilities;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) => inner.ListAsync(In(path), cancellationToken);

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) => inner.StatAsync(In(path), cancellationToken);

    public ValueTask<ResolveResult> ResolveAsync(VfsPath path, CancellationToken cancellationToken) => inner.ResolveAsync(In(path), cancellationToken);

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => inner.OpenReadAsync(In(path), cancellationToken);

    public ValueTask<CreateFileResult> CreateFileAsync(VfsPath path, CancellationToken cancellationToken) => inner.CreateFileAsync(In(path), cancellationToken);

    public ValueTask<CreateDirectoryResult> CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => inner.CreateDirectoryAsync(In(path), cancellationToken);

    public ValueTask<RenameResult> RenameAsync(VfsPath source, VfsPath target, RenameMode mode, CancellationToken cancellationToken) =>
        inner.RenameAsync(In(source), In(target), mode, cancellationToken);

    public ValueTask<DeleteResult> DeleteAsync(VfsPath path, CancellationToken cancellationToken) => inner.DeleteAsync(In(path), cancellationToken);

    private VfsPath In(VfsPath path) => inner.Path(path.Path);
}
