using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>A provider that counts the bytes asked of positional reads, to bound how much indexing reads.</summary>
internal sealed class CountingReads(IFileSystemProvider inner) : IFileSystemProvider
{
    private long _requested;

    public long Requested => Interlocked.Read(ref _requested);

    public string Scheme => inner.Scheme;

    public FileSystemCapabilities Capabilities => inner.Capabilities;

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) => inner.ListAsync(path, cancellationToken);

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) => inner.StatAsync(path, cancellationToken);

    public async ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        OpenReadResult result = await inner.OpenReadAsync(path, cancellationToken);
#pragma warning disable CA2000 // Ownership passes to the caller with the result, as with any provider.
        return result.Value is Opened { Handle: IRandomAccessReadHandle random } ? new Opened(new Handle(this, random)) : result;
#pragma warning restore CA2000
    }

    private sealed class Handle(CountingReads owner, IRandomAccessReadHandle inner) : IRandomAccessReadHandle
    {
        public long Length => inner.Length;

        public ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            Interlocked.Add(ref owner._requested, buffer.Length);
            return inner.ReadAtAsync(offset, buffer, cancellationToken);
        }

        public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) => inner.ReadAsync(buffer, cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
