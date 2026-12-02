using System.Text;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>
/// What an entry name in an archive may be. Names become folder and file names when copied out, so anything that could
/// land outside the target ("zip slip") is refused: absolute paths, drive letters, "." and ".." segments, control
/// characters (docs/adr/0017).
/// </summary>
internal static class ZipEntryName
{
    /// <summary>Longer than any path a file system would accept when copied out; also bounds the work per name.</summary>
    public const int MaxLength = 4096;

    /// <summary>
    /// Splits <paramref name="raw"/> into safe segments. Backslashes count as separators (some Windows tools write
    /// them); empty segments ("a//b") collapse.
    /// </summary>
    /// <param name="raw">The name as stored.</param>
    /// <param name="segments">The folder and file names, outermost first.</param>
    /// <param name="isDirectory">Whether the entry is a folder (its name ends in a separator).</param>
    /// <returns>Whether the name is safe; false leaves the entry out.</returns>
    public static bool TrySplit(string raw, out List<string> segments, out bool isDirectory)
    {
        segments = [];
        isDirectory = false;
        if (raw.Length == 0 || raw.Length > MaxLength || IsSeparator(raw[0]) || (raw.Length >= 2 && raw[1] == ':'))
        {
            return false;   // absolute, or a drive ("C:x" is relative to that drive's current folder: still outside)
        }

        isDirectory = IsSeparator(raw[^1]);
        int start = 0;
        for (int i = 0; i <= raw.Length; i++)
        {
            if (i < raw.Length && !IsSeparator(raw[i]))
            {
                if (char.IsControl(raw[i]))
                {
                    return false;
                }

                continue;
            }

            if (i > start)
            {
                string segment = raw[start..i];
                if (segment is "." or ".." || Encoding.UTF8.GetByteCount(segment) > DirectoryListingBuilder.MaxNameBytes / 3)
                {
                    return false;
                }

                segments.Add(segment);
            }

            start = i + 1;
        }

        return segments.Count > 0;
    }

    private static bool IsSeparator(char c) => c is '/' or '\\';
}
