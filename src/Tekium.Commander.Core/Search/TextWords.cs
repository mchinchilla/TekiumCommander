using System.Globalization;

namespace Tekium.Commander.Core.Search;

/// <summary>What a double click takes of a line (docs/adr/0068): the run of characters of the same kind around a place.</summary>
internal static class TextWords
{
    /// <summary>
    /// The word, the blank or the punctuation that holds character <paramref name="index"/>; past the end, the last
    /// one. Empty only in an empty line.
    /// </summary>
    public static TextMatch At(string line, int index)
    {
        if (line.Length == 0)
        {
            return new TextMatch(0, 0);
        }

        index = Math.Clamp(index, 0, line.Length - 1);
        int kind = Kind(line[index]);
        int start = index;
        while (start > 0 && Kind(line[start - 1]) == kind)
        {
            start--;
        }

        int end = index + 1;
        while (end < line.Length && Kind(line[end]) == kind)
        {
            end++;
        }

        return new TextMatch(start, end - start);
    }

    /// <summary>0 for a word's characters, combining marks included; 1 for blanks; 2 for the rest.</summary>
    private static int Kind(char c)
    {
        if (char.IsLetterOrDigit(c) || c == '_')
        {
            return 0;
        }

        if (char.IsWhiteSpace(c))
        {
            return 1;
        }

        return char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark ? 0 : 2;
    }
}
