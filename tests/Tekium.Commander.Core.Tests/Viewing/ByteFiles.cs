using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Tests.Viewing;

/// <summary>Files as byte arrays and folders as names, enough to stat and read them.</summary>
internal sealed class ByteFiles(string scheme = "bytes") : IFileSystemProvider
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _folders = new(StringComparer.Ordinal);

    public string Scheme { get; } = scheme;

    public FileSystemCapabilities Capabilities => FileSystemCapabilities.None;

    /// <summary>How many bytes were read through every handle.</summary>
    public long BytesRead { get; private set; }

    /// <summary>Handles opened and not yet disposed.</summary>
    public int OpenHandles { get; private set; }

    public VfsPath Add(string path, byte[] content)
    {
        _files[path] = content;
        return new VfsPath(Scheme, path);
    }

    public VfsPath AddFolder(string path)
    {
        _folders.Add(path);
        return new VfsPath(Scheme, path);
    }

    public ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken cancellationToken) =>
        ValueTask.FromResult<ListResult>(new NotFound(path));

    public ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken cancellationToken)
    {
        StatResult result = _files.TryGetValue(path.Path, out byte[]? content)
            ? new Found(new EntrySnapshot(path, FileEntryKind.File, FileEntryAttributes.None, content.Length, 0, null, null))
            : _folders.Contains(path.Path)
                ? new Found(new EntrySnapshot(path, FileEntryKind.Directory, FileEntryAttributes.None, 0, 0, null, null))
                : new NotFound(path);
        return ValueTask.FromResult(result);
    }

    public ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (_folders.Contains(path.Path))
        {
            return ValueTask.FromResult<OpenReadResult>(new NotAFile(path));
        }

        if (!_files.TryGetValue(path.Path, out byte[]? content))
        {
            return ValueTask.FromResult<OpenReadResult>(new NotFound(path));
        }

        OpenHandles++;
#pragma warning disable CA2000 // Ownership of the handle passes to the caller with the result.
        return ValueTask.FromResult<OpenReadResult>(new Opened(new Handle(this, content)));
#pragma warning restore CA2000
    }

    private sealed class Handle(ByteFiles owner, byte[] content) : IReadHandle
    {
        private int _position;

        public ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            int count = Math.Min(buffer.Length, content.Length - _position);
            content.AsSpan(_position, count).CopyTo(buffer.Span);
            _position += count;
            owner.BytesRead += count;
            return ValueTask.FromResult<ReadResult>(new BytesRead(count));
        }

        public ValueTask DisposeAsync()
        {
            owner.OpenHandles--;
            return ValueTask.CompletedTask;
        }
    }
}
