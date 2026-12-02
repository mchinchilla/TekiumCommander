using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>
/// Turns an archive's entries into an <see cref="ArchiveIndex{T}"/>: folders the names imply are created, unsafe names
/// and clashes are left out, and each folder's children end up contiguous. Allocates per entry, once per archive
/// version; listing afterwards does not.
/// </summary>
/// <typeparam name="T">The format's per-entry data.</typeparam>
internal sealed class ArchiveIndexBuilder<T>
    where T : struct
{
    private readonly List<ArchiveNode<T>> _nodes = [];
    private readonly ArrayBufferWriter<byte> _names = new();
    private readonly Dictionary<ArchiveNodeKey, int> _byName = [];
    private readonly long _archiveTicks;
    private readonly DuplicateRule _duplicates;
    private int _rejected;

    /// <param name="archiveLastWriteUtcTicks">The archive file's time: its root's, and any entry's without a valid one.</param>
    /// <param name="duplicates">Which of two entries with the same name stays.</param>
    public ArchiveIndexBuilder(long archiveLastWriteUtcTicks, DuplicateRule duplicates)
    {
        _archiveTicks = archiveLastWriteUtcTicks;
        _duplicates = duplicates;
        _nodes.Add(new ArchiveNode<T>(0, 0, -1, FileEntryKind.Directory, 0, archiveLastWriteUtcTicks, null, default));
    }

    /// <summary>Counts an entry left out before reaching the tree (a kind the format does not serve).</summary>
    public void Reject() => _rejected++;

    /// <summary>Adds one entry.</summary>
    /// <param name="name">The name as stored; a trailing separator makes it a folder.</param>
    /// <param name="kind">File, folder or link; a folder's size and data are ignored.</param>
    /// <param name="size">Content length.</param>
    /// <param name="lastWriteUtcTicks">Its time; 0 takes the archive's.</param>
    /// <param name="unixMode">Permission bits, if the archive has them.</param>
    /// <param name="data">What the format needs to read the content.</param>
    public void Add(string name, FileEntryKind kind, long size, long lastWriteUtcTicks, int? unixMode, T data)
    {
        if (lastWriteUtcTicks == 0)
        {
            lastWriteUtcTicks = _archiveTicks;   // never shown, nor copied out, as year 1
        }

        if (!ArchiveEntryName.TrySplit(name, out List<string> segments, out bool isDirectory))
        {
            _rejected++;
            return;
        }

        isDirectory |= kind == FileEntryKind.Directory;
        int parent = ArchiveIndex<T>.Root;
        for (int i = 0; i < segments.Count; i++)
        {
            bool last = i == segments.Count - 1;
            var key = new ArchiveNodeKey(parent, segments[i]);
            if (_byName.TryGetValue(key, out int existing))
            {
                ArchiveNode<T> node = _nodes[existing];
                if (last)
                {
                    bool wasDirectory = node.Kind == FileEntryKind.Directory;
                    if (isDirectory && wasDirectory)
                    {
                        _nodes[existing] = node with { LastWriteUtcTicks = lastWriteUtcTicks, UnixMode = unixMode };
                    }
                    else if (!isDirectory && !wasDirectory && _duplicates == DuplicateRule.LastWins)
                    {
                        _rejected++;   // the earlier version
                        _nodes[existing] = node with { Kind = kind, Size = size, LastWriteUtcTicks = lastWriteUtcTicks, UnixMode = unixMode, Data = data };
                    }
                    else
                    {
                        _rejected++;   // a duplicate where the first wins, or a file where a folder is (or the reverse)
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
            ArchiveNode<T> added = last && !isDirectory
                ? new ArchiveNode<T>(offset, length, parent, kind, size, lastWriteUtcTicks, unixMode, data)
                : new ArchiveNode<T>(offset, length, parent, FileEntryKind.Directory, 0, lastWriteUtcTicks, last ? unixMode : null, default);
            parent = _nodes.Count;
            _byName.Add(key, parent);
            _nodes.Add(added);
        }
    }

    /// <summary>The file already added under <paramref name="name"/>, as stored: what a tar hard link points to.</summary>
    public bool TryGetFile(string name, [NotNullWhen(true)] out ArchiveNode<T>? file)
    {
        file = null;
        if (!ArchiveEntryName.TrySplit(name, out List<string> segments, out _))
        {
            return false;
        }

        int node = ArchiveIndex<T>.Root;
        foreach (string segment in segments)
        {
            if (!_byName.TryGetValue(new ArchiveNodeKey(node, segment), out node))
            {
                return false;
            }
        }

        if (_nodes[node].Kind != FileEntryKind.File)
        {
            return false;
        }

        file = _nodes[node];
        return true;
    }

    public ArchiveIndex<T> Build(long archiveLength)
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

        var nodes = new ArchiveNode<T>[count];
        for (int i = 0; i < count; i++)
        {
            nodes[i] = _nodes[i] with { FirstChild = firsts[i], ChildCount = firsts[i + 1] - firsts[i] };
        }

        return new ArchiveIndex<T>(archiveLength, _names.WrittenSpan.ToArray(), nodes, children, _byName, _rejected);
    }
}
