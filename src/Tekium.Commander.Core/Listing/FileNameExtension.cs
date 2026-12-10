namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Where a file name's extension starts. One rule for what the panel shows apart, what it sorts by, where a conflict's
/// number goes and what a pack suggests: the last dot, except that a compressed tar ("archive.tar.gz") is one
/// extension. Spans only: the panel sorts by it.
/// </summary>
public static class FileNameExtension
{
    /// <summary>
    /// The index of the dot the extension follows, or -1 when there is none: no dot, a leading dot only (".bashrc"), or a
    /// trailing dot ("name."). In a path, only its last part is looked at.
    /// </summary>
    public static int Start(ReadOnlySpan<char> name)
    {
        // A found files tab names its entries by their whole path (docs/adr/0060): a dot in a folder of it is no
        // extension. No name read from a folder holds '/', nor '\' on Windows.
        int part = name.LastIndexOfAny('/', '\\') + 1;
        ReadOnlySpan<char> last = name[part..];
        int dot = last.LastIndexOf('.');
        if (dot <= 0 || dot == last.Length - 1)
        {
            return -1;
        }

        int previous = last[..dot].LastIndexOf('.');
        return part + (previous > 0 && last[previous..dot].Equals(".tar", StringComparison.OrdinalIgnoreCase) ? previous : dot);
    }

    /// <summary>The extension without its dot; empty when there is none.</summary>
    public static ReadOnlySpan<char> Of(ReadOnlySpan<char> name)
    {
        int start = Start(name);
        return start < 0 ? [] : name[(start + 1)..];
    }
}
