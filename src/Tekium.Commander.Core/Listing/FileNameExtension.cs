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
    /// trailing dot ("name.").
    /// </summary>
    public static int Start(ReadOnlySpan<char> name)
    {
        int dot = name.LastIndexOf('.');
        if (dot <= 0 || dot == name.Length - 1)
        {
            return -1;
        }

        int previous = name[..dot].LastIndexOf('.');
        return previous > 0 && name[previous..dot].Equals(".tar", StringComparison.OrdinalIgnoreCase) ? previous : dot;
    }

    /// <summary>The extension without its dot; empty when there is none.</summary>
    public static ReadOnlySpan<char> Of(ReadOnlySpan<char> name)
    {
        int start = Start(name);
        return start < 0 ? [] : name[(start + 1)..];
    }
}
