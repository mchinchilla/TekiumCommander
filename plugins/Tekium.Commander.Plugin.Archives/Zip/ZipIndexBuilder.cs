using System.Buffers;
using System.Text;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// Turns central directory records into a <see cref="ZipIndex"/>: folders the names imply are created, unsafe names
/// and clashes are left out, and each folder's children end up contiguous. Allocates per entry, once per archive
/// version; listing afterwards does not.
/// </summary>
internal sealed class ZipIndexBuilder
{
    private const int UnixHost = 3;
    private const uint UnixTypeMask = 0xF000;
    private const uint UnixSymbolicLink = 0xA000;

    private readonly List<ZipNode> _nodes = [];
    private readonly ArrayBufferWriter<byte> _names = new();
    private readonly Dictionary<ZipNodeKey, int> _byName = [];
    private readonly long _archiveTicks;
    private int _rejected;

    /// <param name="archiveLastWriteUtcTicks">The archive file's time: its root's, and any entry's without a valid one.</param>
    public ZipIndexBuilder(long archiveLastWriteUtcTicks)
    {
        _archiveTicks = archiveLastWriteUtcTicks;
        _nodes.Add(new ZipNode(0, 0, -1, FileEntryKind.Directory, 0, 0, 0, archiveLastWriteUtcTicks, 0, 0, 0, null));
    }

    public void Add(ZipRecord record)
    {
        if (record.LastWriteUtcTicks == 0)
        {
            record = record with { LastWriteUtcTicks = _archiveTicks };   // never shown, nor copied out, as year 1
        }

        if (!ZipEntryName.TrySplit(record.Name, out List<string> segments, out bool isDirectory))
        {
            _rejected++;
            return;
        }

        int parent = ZipIndex.Root;
        for (int i = 0; i < segments.Count; i++)
        {
            bool last = i == segments.Count - 1;
            var key = new ZipNodeKey(parent, segments[i]);
            if (_byName.TryGetValue(key, out int existing))
            {
                ZipNode node = _nodes[existing];
                if (last)
                {
                    if (isDirectory && node.Kind == FileEntryKind.Directory)
                    {
                        _nodes[existing] = node with { LastWriteUtcTicks = record.LastWriteUtcTicks, UnixMode = Mode(record) };
                    }
                    else
                    {
                        _rejected++;   // a duplicate, or a file where a folder is (or the reverse): the first one wins
                    }

                    return;
                }

                if (node.Kind != FileEntryKind.Directory)
                {
                    _rejected++;   // "a" is a file and "a/b" wants it to be a folder
                    return;
                }

                parent = existing;
                continue;
            }

            int offset = _names.WrittenCount;
            int length = (int)Encoding.UTF8.GetBytes(segments[i], _names);
            ZipNode added = last && !isDirectory
                ? new ZipNode(offset, length, parent, Kind(record), record.Size, record.CompressedSize, record.LocalHeaderOffset, record.LastWriteUtcTicks, record.Method, record.Flags, record.Crc, Mode(record))
                : new ZipNode(offset, length, parent, FileEntryKind.Directory, 0, 0, 0, record.LastWriteUtcTicks, 0, 0, 0, last ? Mode(record) : null);
            parent = _nodes.Count;
            _byName.Add(key, parent);
            _nodes.Add(added);
        }
    }

    public ZipIndex Build(long archiveLength)
    {
        // Counting sort by parent: each folder's children become one contiguous range, in archive order.
        int count = _nodes.Count;
        int[] firsts = new int[count + 1];
        for (int i = 1; i < count; i++)
        {
            firsts[_nodes[i].Parent + 1]++;
        }

        for (int i = 1; i <= count; i++)
        {
            firsts[i] += firsts[i - 1];
        }

        int[] children = new int[Math.Max(count - 1, 0)];
        int[] filled = new int[count];
        for (int i = 1; i < count; i++)
        {
            int parent = _nodes[i].Parent;
            children[firsts[parent] + filled[parent]++] = i;
        }

        var nodes = new ZipNode[count];
        for (int i = 0; i < count; i++)
        {
            nodes[i] = _nodes[i] with { FirstChild = firsts[i], ChildCount = firsts[i + 1] - firsts[i] };
        }

        return new ZipIndex(archiveLength, _names.WrittenSpan.ToArray(), nodes, children, _byName, _rejected);
    }

    private static FileEntryKind Kind(in ZipRecord record) =>
        record.MadeByHost == UnixHost && ((record.ExternalAttributes >> 16) & UnixTypeMask) == UnixSymbolicLink
            ? FileEntryKind.SymbolicLink
            : FileEntryKind.File;

    /// <summary>Permission bits only, from archives made on Unix: never setuid, setgid or sticky.</summary>
    private static int? Mode(in ZipRecord record) =>
        record.MadeByHost == UnixHost && (record.ExternalAttributes >> 16) != 0 ? (int)((record.ExternalAttributes >> 16) & 0x1FF) : null;
}
