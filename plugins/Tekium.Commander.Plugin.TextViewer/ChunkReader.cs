using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>
/// Reads a file at any offset through its provider. With a random-access handle (the local disk, SFTP, an entry stored
/// in a tar) that is direct. With a sequential one (a compressed zip entry) each <see cref="ReadCursor"/> keeps its own
/// handle, and going back reopens it and reads forward again (docs/adr/0035 §5). Not thread-safe: the document calls
/// it one operation at a time.
/// </summary>
internal sealed class ChunkReader(IFileSystemProvider provider, VfsPath path, IReadHandle handle) : IAsyncDisposable
{
    private readonly Sequential _index = new(handle);
    private readonly Sequential _lines = new(null);
    private byte[]? _skip;

    /// <summary>Fills <paramref name="buffer"/> from <paramref name="offset"/>; fewer bytes only at the end of the file.</summary>
    public async ValueTask<ReadResult> ReadAtAsync(long offset, Memory<byte> buffer, ReadCursor cursor, CancellationToken cancellationToken)
    {
        if (handle is IRandomAccessReadHandle random)
        {
            return await FillAsync(buffer, (slice, token) => random.ReadAtAsync(offset + (buffer.Length - slice.Length), slice, token), cancellationToken).ConfigureAwait(false);
        }

        Sequential reader = cursor == ReadCursor.Index ? _index : _lines;
        if (reader.Handle is null || offset < reader.Position)
        {
            OpenReadResult reopened = await provider.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
            (IReadHandle? fresh, ReadResult notOpened) = reopened switch
            {
                Opened opened => (opened.Handle, default(ReadResult)),

                // The file went away or changed hands between two reads: for this document, a failed read.
                NotFound => ((IReadHandle?)null, new Failed(path, 0)),
                NotAFile => (null, new Failed(path, 0)),
                Denied => (null, new Failed(path, 0)),
                Locked => (null, new Failed(path, 0)),
                Unreadable unreadable => (null, unreadable),
                Unavailable unavailable => (null, unavailable),
                Failed failed => (null, failed),
                Cancelled cancelled => (null, cancelled),
            };
            if (fresh is null)
            {
                return notOpened;
            }

            if (reader.Handle is not null)
            {
                await reader.Handle.DisposeAsync().ConfigureAwait(false);
            }

            reader.Handle = fresh;
            reader.Position = 0;
        }

        IReadHandle current = reader.Handle;
        while (reader.Position < offset)
        {
            _skip ??= new byte[64 * 1024];
            int want = (int)Math.Min(_skip.Length, offset - reader.Position);
            ReadResult skipped = await FillAsync(_skip.AsMemory(0, want), current.ReadAsync, cancellationToken).ConfigureAwait(false);
            if (skipped.Value is not BytesRead { Count: > 0 } read)
            {
                return skipped;
            }

            reader.Position += read.Count;
            if (read.Count < want)
            {
                return new BytesRead(0);   // the file ends before the offset
            }
        }

        ReadResult result = await FillAsync(buffer, current.ReadAsync, cancellationToken).ConfigureAwait(false);
        if (result.Value is BytesRead done)
        {
            reader.Position += done.Count;
        }

        return result;
    }

    public async ValueTask DisposeAsync()
    {
        // The handle given at construction is the random-access one, or the index cursor's until it was replaced.
        if (handle is IRandomAccessReadHandle)
        {
            await handle.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (_index.Handle is not null)
        {
            await _index.Handle.DisposeAsync().ConfigureAwait(false);
        }

        if (_lines.Handle is not null)
        {
            await _lines.Handle.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Reads until <paramref name="buffer"/> is full or the file ends: a read may return fewer bytes than asked.</summary>
    private static async ValueTask<ReadResult> FillAsync(Memory<byte> buffer, Func<Memory<byte>, CancellationToken, ValueTask<ReadResult>> read, CancellationToken cancellationToken)
    {
        int filled = 0;
        while (filled < buffer.Length)
        {
            ReadResult result = await read(buffer[filled..], cancellationToken).ConfigureAwait(false);
            switch (result)
            {
                case BytesRead { Count: 0 }:
                    return new BytesRead(filled);
                case BytesRead got:
                    filled += got.Count;
                    break;
                case Unreadable:
                case Unavailable:
                case Failed:
                case Cancelled:
                    return result;
            }
        }

        return new BytesRead(filled);
    }

    /// <summary>One forward-only reader of a sequential file.</summary>
    private sealed class Sequential(IReadHandle? handle)
    {
        public IReadHandle? Handle { get; set; } = handle;

        public long Position { get; set; }
    }
}
