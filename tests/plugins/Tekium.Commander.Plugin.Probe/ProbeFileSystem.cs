using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Probe;

/// <summary>Scheme <c>probe</c>: a root folder holding one file, <c>hello.txt</c>.</summary>
public sealed class ProbeFileSystem : IFileSystemProvider
{
    public string Scheme => "probe";

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (path.Path != "/")
        {
            return ValueTask.FromResult<ListResult>(new NotFound(path));
        }

        using var builder = new DirectoryListingBuilder();
        builder.Add("hello.txt".AsSpan(), FileEntryKind.File, FileEntryAttributes.None, 5, 0);
        return ValueTask.FromResult<ListResult>(new Listed(builder.Build(path)));
    }

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<StatResult>(new NotFound(path));

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<OpenReadResult>(new NotFound(path));
}
