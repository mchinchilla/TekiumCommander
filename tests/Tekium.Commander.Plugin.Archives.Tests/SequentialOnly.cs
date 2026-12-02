using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>A provider whose files can only be read front to back, like an entry inside another archive.</summary>
internal sealed class SequentialOnly(IFileSystemProvider inner) : IFileSystemProvider
{
    public string Scheme => inner.Scheme;

    public FileSystemCapabilities Capabilities => inner.Capabilities;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) => inner.ListAsync(path, cancellationToken);

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) => inner.StatAsync(path, cancellationToken);

    public async ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        OpenReadResult result = await inner.OpenReadAsync(path, cancellationToken);
#pragma warning disable CA2000 // Ownership passes to the caller with the result, as with any provider.
        return result.Value is Opened opened ? new Opened(new Handle(opened.Handle)) : result;
#pragma warning restore CA2000
    }

    private sealed class Handle(IReadHandle inner) : IReadHandle
    {
        public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) => inner.ReadAsync(buffer, cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
