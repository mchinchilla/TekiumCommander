using SharpCompress.Archives.Rar;
using SharpCompress.Common;
using SharpCompress.Readers;
using SharpCompress.Readers.Rar;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>
/// A RAR archive in the library (docs/adr/0043 §5). The archive is listed whole, but read with the library's forward
/// reader, kept where it stopped:
/// <list type="bullet">
/// <item>A solid archive is one stream: each file's decoding needs every file before it, and the library's direct
/// access to an entry gives wrong bytes, or throws, instead of saying so. Reading in archive order decodes it once.</item>
/// <item>The reader checks each file against its CRC-32 or its BLAKE2 hash, whichever the archive keeps; direct access
/// checks neither. In a plain archive the reader skips the files before the one wanted without decoding them.</item>
/// </list>
/// </summary>
internal sealed class RarSession : LibrarySession
{
    private RarArchive? _archive;
    private RarArchiveEntry[] _entries = [];
    private RarReader? _reader;
    private int _at = -1;      // the ordinal of the reader's current entry
    private Stream? _content;

    public override List<LibraryEntry> List()
    {
        EnsureOpen();
        if (!_archive!.IsComplete)
        {
            throw new IncompleteArchiveException("A volume of a multi-volume archive.");
        }

        var entries = new List<LibraryEntry>(_entries.Length);
        for (int i = 0; i < _entries.Length; i++)
        {
            RarArchiveEntry entry = _entries[i];

            // No CRC of ours (0): the reader checks the content itself, at its end. The library's Crc is the first
            // bytes of the BLAKE2 hash when that is what the archive keeps.
            entries.Add(new LibraryEntry(
                entry.Key ?? string.Empty,
                entry.IsDirectory ? FileEntryKind.Directory : FileEntryKind.File,
                entry.Size,
                LibraryEntry.Ticks(entry.LastModifiedTime),
                null,
                new LibraryEntryData(i, 0, entry.IsEncrypted),
                Kept: true));
        }

        return entries;
    }

    public override Stream Open(int ordinal)
    {
        EnsureOpen();
        _content?.Dispose();
        _content = null;
        if (_reader is null || _at >= ordinal)
        {
            Drop();
            Source.Position = 0;
            _reader = RarReader.Open(Source, new ReaderOptions { LeaveStreamOpen = true });
        }

        while (_at < ordinal)
        {
            if (!_reader.MoveToNextEntry())
            {
                throw new InvalidDataException("The archive ends before its entries.");
            }

            _at++;
        }

        if (!string.Equals(_reader.Entry.Key, _entries[ordinal].Key, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The archive's entries are not where its listing put them.");
        }

        _content = _reader.OpenEntryStream();
        return _content;
    }

    /// <summary>The entry was read to its listed size: one more read, which must find its end, has the reader check it.</summary>
    public override void Finished(int ordinal)
    {
        if (_content is not null && _content.Read(new byte[1], 0, 1) != 0)
        {
            throw new InvalidDataException("The entry is longer than its listed size.");
        }
    }

    /// <summary>Let go without reading the rest: a solid archive's reader would decode it to get past it.</summary>
    public override void Abandon() => Drop();

    public override long Rank(int ordinal) =>
        _reader is not null && _at < ordinal ? 2L + _at
        : _archive is not null ? 1
        : 0;

    protected override void Close()
    {
        Drop();
        _archive?.Dispose();
        _archive = null;
    }

    private void EnsureOpen()
    {
        if (_archive is not null)
        {
            return;
        }

        _archive = RarArchive.Open(Source, new ReaderOptions { LeaveStreamOpen = true });
        _entries = [.. _archive.Entries];
    }

    private void Drop()
    {
        _reader?.Cancel();   // its entry stream then closes without skipping the rest
        _content?.Dispose();
        _content = null;
        _reader?.Dispose();
        _reader = null;
        _at = -1;
    }
}
