using System.IO.Compression;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// Reads one entry's content, stored or deflated. Owns the archive handle it was given, for the life of this open only
/// (docs/adr/0016). At the end the size and CRC must match the central directory; an entry that inflates past its
/// declared size stops there (a zip bomb cannot fill the disk) and is <see cref="UnreadableReason.Damaged"/>.
/// </summary>
internal sealed class ZipEntryReader : IReadHandle
{
    private const ushort Stored = 0;

    private readonly IRandomAccessReadHandle _archive;
    private readonly VfsPath _path;
    private readonly long _dataStart;
    private readonly long _size;
    private readonly uint _expectedCrc;
    private readonly ContainerRangeStream? _compressed;
    private readonly DeflateStream? _inflater;
    private Crc32 _crc = new();
    private long _produced;
    private bool _ended;

    public ZipEntryReader(IRandomAccessReadHandle archive, VfsPath path, long size, in ZipEntryData entry, long dataStart)
    {
        _archive = archive;
        _path = path;
        _dataStart = dataStart;
        _size = size;
        _expectedCrc = entry.Crc;
        if (entry.Method != Stored)
        {
            _compressed = new ContainerRangeStream(archive, dataStart, entry.CompressedSize);
            _inflater = new DeflateStream(_compressed, CompressionMode.Decompress, leaveOpen: true);
        }
    }

    public async ValueTask<ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new Cancelled();
        }

        if (_ended || buffer.Length == 0)
        {
            return new BytesRead(0);
        }

        ReadResult read = _inflater is null
            ? await ReadStoredAsync(buffer, cancellationToken).ConfigureAwait(false)
            : await InflateAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read.Value is not BytesRead bytes)
        {
            return read;
        }

        if (bytes.Count == 0)
        {
            _ended = true;
            return _produced == _size && _crc.Value == _expectedCrc ? read : Damaged();
        }

        if (_produced + bytes.Count > _size)
        {
            _ended = true;
            return Damaged();
        }

        _crc.Append(buffer.Span[..bytes.Count]);
        _produced += bytes.Count;
        return read;
    }

    public async ValueTask DisposeAsync()
    {
        if (_inflater is not null)
        {
            await _inflater.DisposeAsync().ConfigureAwait(false);
        }

        if (_compressed is not null)
        {
            await _compressed.DisposeAsync().ConfigureAwait(false);
        }

        await _archive.DisposeAsync().ConfigureAwait(false);
    }

    private async ValueTask<ReadResult> ReadStoredAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        long remaining = _size - _produced;
        if (remaining == 0)
        {
            return new BytesRead(0);
        }

        // One byte past the declared end would be detected, but stored data has no more than its size to give.
        ReadResult read = await _archive.ReadAtAsync(_dataStart + _produced, buffer[..(int)Math.Min(buffer.Length, remaining)], cancellationToken).ConfigureAwait(false);
        return read.Value is BytesRead { Count: 0 } ? Damaged() : read;   // the archive ends inside the entry
    }

    /// <remarks>
    /// The one catch in the reader: <see cref="InvalidDataException"/> is DeflateStream's only way to say the data is
    /// damaged, an expected result here (docs/adr/0017). A read of the archive that failed first wins over it.
    /// </remarks>
    private async ValueTask<ReadResult> InflateAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        int count;
        try
        {
            // Ask for one byte more than is left, so an entry that inflates past its size is caught here.
            long left = _size - _produced + 1;
            count = await _inflater!.ReadAsync(buffer[..(int)Math.Min(buffer.Length, left)], cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            return _compressed!.Failure is { } cause ? cause : Damaged();
        }

        if (_compressed!.Failure is { } failure)
        {
            return failure;
        }

        return new BytesRead(count);
    }

    private Unreadable Damaged() => new(_path, UnreadableReason.Damaged);
}
