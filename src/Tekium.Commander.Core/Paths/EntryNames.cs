using System.Buffers;

namespace Tekium.Commander.Core.Paths;

/// <summary>
/// A name typed for one entry (F7, Shift+F6; docs/adr/0053), and what the rename dialog selects of the current one.
/// Pure string work: the system still refuses what it refuses, and says so.
/// </summary>
internal static class EntryNames
{
    /// <summary>What a Windows disk refuses in a name, whatever the running system: control characters and &lt;&gt;:"/\|?*.</summary>
    private static readonly SearchValues<char> WindowsInvalid = SearchValues.Create(
        "\0\u0001\u0002\u0003\u0004\u0005\u0006\u0007\b\t\n\u000B\f\r\u000E\u000F\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001A\u001B\u001C\u001D\u001E\u001F<>:\"/\\|?*");

    /// <summary>
    /// One name, not a path: not empty, not "." or "..", without '/' or NUL. On a Windows disk
    /// (<paramref name="windows"/>), also without its reserved characters and not ending in a dot or a space, which
    /// Windows drops from a path: "x." would rename "x" to itself and report success.
    /// </summary>
    public static bool IsValid(string name, bool windows)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0 || name is "." or ".." || name.Contains('/', StringComparison.Ordinal) || name.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        return !windows || (name.AsSpan().IndexOfAny(WindowsInvalid) < 0 && name[^1] is not ('.' or ' '));
    }

    /// <summary>
    /// How much of <paramref name="name"/> the rename dialog selects: a file's name without its last extension, as
    /// Finder and Total Commander do, so typing keeps ".txt". A folder, a name starting with its only dot (".bashrc")
    /// and a name without a dot are selected whole.
    /// </summary>
    public static int StemLength(string name, bool folder)
    {
        ArgumentNullException.ThrowIfNull(name);
        int dot = name.AsSpan().LastIndexOf('.');
        return folder || dot <= 0 ? name.Length : dot;
    }
}
