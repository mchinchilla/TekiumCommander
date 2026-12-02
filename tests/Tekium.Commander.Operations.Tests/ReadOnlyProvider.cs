using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Operations.Tests;

/// <summary>A provider without writes, like an archive opened for browsing.</summary>
internal sealed class ReadOnlyProvider : IFileSystemProvider
{
    public string Scheme => "ro";

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<ListResult>(new NotFound(path));

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<StatResult>(new NotFound(path));

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<OpenReadResult>(new NotFound(path));
}
