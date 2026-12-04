using System.Diagnostics.CodeAnalysis;
using SharpCompress.Archives.SevenZip;
using SharpCompress.IO;
using SharpCompress.Readers;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>
/// A 7z archive in the library (docs/adr/0043 §5). Files are compressed in blocks, often one block for many files
/// (solid); the library opens each entry by decoding its block from the start, so reading every file of a block that
/// way decodes it once per file. Here, after an entry is read whole, the block's decoder is kept where it stopped, and
/// a later entry of the same block continues from there, decoding only what lies between.
/// </summary>
internal sealed class SevenZipSession : LibrarySession
{
    /// <summary>7z's flag, in the attributes, for Unix mode bits in their high half (p7zip's convention).</summary>
    private const int UnixExtension = 0x8000;

    private SevenZipArchive? _archive;
    private SevenZipArchiveEntry[] _entries = [];

    /// <summary>The block each entry's content is in, numbered from 1; 0 for entries with none (folders, empty files).</summary>
    private int[] _blocks = [];

    private Stream? _entry;     // the library's stream for the entry opened last: owns the block's decoder
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Owned by _entry, the library's stream over it, which disposes it.")]
    private Stream? _block;     // that decoder, positioned at the end of what was read
    private int _blockNumber;
    private int _next = -1;     // the ordinal after the last one read whole from _block; -1 when it cannot continue

    public override List<LibraryEntry> List()
    {
        EnsureOpen();
        var entries = new List<LibraryEntry>(_entries.Length);
        for (int i = 0; i < _entries.Length; i++)
        {
            SevenZipArchiveEntry entry = _entries[i];
            int? attributes = entry.ExtendedAttrib;   // Attrib has the Unix half cut off
            int? mode = attributes is int bits && (bits & UnixExtension) != 0 ? (bits >>> 16) & 0xFFFF : null;
            FileEntryKind kind = entry.IsDirectory ? FileEntryKind.Directory
                : (mode & 0xF000) == 0xA000 ? FileEntryKind.SymbolicLink
                : FileEntryKind.File;
            // The library calls a file with no block, an empty one, encrypted: it has nothing to decrypt.
            bool encrypted = entry.IsEncrypted && _blocks[i] > 0;
            entries.Add(new LibraryEntry(
                entry.Key ?? string.Empty,
                kind,
                entry.Size,
                LibraryEntry.Ticks(entry.LastModifiedTime),
                mode & 0xFFF,
                new LibraryEntryData(i, (uint)entry.Crc, encrypted),
                Kept: !entry.IsAnti));
        }

        return entries;
    }

    public override Stream Open(int ordinal)
    {
        EnsureOpen();
        int block = _blocks[ordinal];
        if (_block is not null && _next >= 0 && block == _blockNumber && ordinal >= _next)
        {
            long between = 0;
            for (int i = _next; i < ordinal; i++)
            {
                between += _blocks[i] == block ? _entries[i].Size : 0;
            }

            Discard(_block, between);
            _next = -1;
            return _block;
        }

        Drop();
        _entry = _entries[ordinal].OpenEntryStream();
        if (_entry is IStreamStack stack && block > 0)
        {
            // The entry stream is a window on the block's decoder, which the library has moved to the entry's start.
            _block = stack.BaseStream();
            _blockNumber = block;
            return _block;
        }

        return _entry;
    }

    public override void Finished(int ordinal) => _next = _block is null ? -1 : ordinal + 1;

    public override void Abandon() => Drop();

    public override long Rank(int ordinal) =>
        _block is not null && _next >= 0 && ordinal < _blocks.Length && _blocks[ordinal] == _blockNumber && ordinal >= _next ? 2L + _next
        : _archive is not null ? 1
        : 0;

    protected override void Close()
    {
        Drop();
        _archive?.Dispose();
        _archive = null;
    }

    private static void Discard(Stream stream, long count)
    {
        byte[] scratch = new byte[64 * 1024];
        while (count > 0)
        {
            int read = stream.Read(scratch, 0, (int)Math.Min(scratch.Length, count));
            if (read == 0)
            {
                throw new InvalidDataException("The block ends before the entries in it.");
            }

            count -= read;
        }
    }

    private void EnsureOpen()
    {
        if (_archive is not null)
        {
            return;
        }

        _archive = SevenZipArchive.Open(Source, new ReaderOptions { LeaveStreamOpen = true });
        _entries = [.. _archive.Entries];
        _blocks = new int[_entries.Length];
        int block = 0;
        for (int i = 0; i < _entries.Length; i++)
        {
            SevenZipArchiveEntry entry = _entries[i];
            if (entry.IsDirectory || entry.Size <= 0)
            {
                continue;
            }

            // The library marks every file of a block but its first as solid; a block's files are consecutive.
            if (!entry.IsSolid)
            {
                block++;
            }

            _blocks[i] = block;
        }
    }

    private void Drop()
    {
        _entry?.Dispose();
        _entry = null;
        _block = null;
        _blockNumber = 0;
        _next = -1;
    }
}
