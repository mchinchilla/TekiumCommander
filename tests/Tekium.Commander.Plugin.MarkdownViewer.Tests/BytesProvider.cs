using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.MarkdownViewer.Tests;

/// <summary>Files in memory, read at any offset or only in order: the two kinds of handle a provider may give.</summary>
internal sealed class BytesProvider(bool randomAccess) : IFileSystemProvider
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public string Scheme => "bytes";

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    public int Opens { get; private set; }

    public int OpenHandles { get; private set; }

    public VfsPath Add(string path, byte[] content)
    {
        _files[path] = content;
        return new VfsPath(Scheme, path);
    }

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<ListResult>(new NotFound(path));

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<StatResult>(_files.TryGetValue(path.Path, out byte[]? content)
            ? new Found(new EntrySnapshot(path, FileEntryKind.File, FileEntryAttributes.None, content.Length, 0, null, null))
            : new NotFound(path));

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (!_files.TryGetValue(path.Path, out byte[]? content))
        {
            return ValueTask.FromResult<OpenReadResult>(new NotFound(path));
        }

        Opens++;
        OpenHandles++;
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
        return ValueTask.FromResult<OpenReadResult>(new Opened(randomAccess ? new RandomHandle(this, content) : new SequentialHandle(this, content)));
#pragma warning restore CA2000
    }

    private class SequentialHandle(BytesProvider owner, byte[] content) : IReadHandle
    {
        private int _position;

        protected byte[] Content => content;

        public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            // Short reads on purpose: callers must loop.
            int count = Math.Min(Math.Min(buffer.Length, 1000), content.Length - _position);
            content.AsSpan(_position, count).CopyTo(buffer.Span);
            _position += count;
            return ValueTask.FromResult<ReadResult>(new BytesRead(count));
        }

        public ValueTask DisposeAsync()
        {
            owner.OpenHandles--;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RandomHandle(BytesProvider owner, byte[] content) : SequentialHandle(owner, content), IRandomAccessReadHandle
    {
        public long Length => Content.Length;

        public ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            int count = (int)Math.Max(0, Math.Min(buffer.Length, Content.Length - offset));
            Content.AsSpan((int)offset, count).CopyTo(buffer.Span);
            return ValueTask.FromResult<ReadResult>(new BytesRead(count));
        }
    }
}
