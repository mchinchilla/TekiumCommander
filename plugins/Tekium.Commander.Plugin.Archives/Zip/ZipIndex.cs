namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// An archive's tree, built once from its central directory and kept while the archive does not change
/// (docs/adr/0017). Listing a folder reads names straight from one shared UTF-8 buffer: no allocation per entry.
/// </summary>
internal sealed class ZipIndex(long archiveLength, byte[] names, ZipNode[] nodes, int[] children, Dictionary<ZipNodeKey, int> byName, int rejected)
{
    /// <summary>Node 0: the archive's root folder.</summary>
    public const int Root = 0;

    /// <summary>Length of the archive file the index was read from.</summary>
    public long ArchiveLength { get; } = archiveLength;

    /// <summary>Entries left out: unsafe names (absolute, "..", control characters), duplicates, file/folder clashes.</summary>
    public int Rejected { get; } = rejected;

    public int Count => nodes.Length;

    public ref readonly ZipNode this[int node] => ref nodes[node];

    /// <summary>UTF-8 name of <paramref name="node"/>.</summary>
    public ReadOnlySpan<byte> Name(int node) => names.AsSpan(nodes[node].NameOffset, nodes[node].NameLength);

    public ReadOnlySpan<int> ChildrenOf(int node) => children.AsSpan(nodes[node].FirstChild, nodes[node].ChildCount);

    /// <summary>
    /// The node at an inner path ("/", "/a/b"), one segment at a time; empty segments are skipped. Case-sensitive, like
    /// zip names. Allocates a string per segment: for stat and open, never for listing.
    /// </summary>
    public bool TryFind(string path, out int node)
    {
        node = Root;
        foreach (Range segment in path.AsSpan().Split('/'))
        {
            ReadOnlySpan<char> name = path.AsSpan()[segment];
            if (name.Length > 0 && !byName.TryGetValue(new ZipNodeKey(node, name.ToString()), out node))
            {
                return false;
            }
        }

        return true;
    }
}
