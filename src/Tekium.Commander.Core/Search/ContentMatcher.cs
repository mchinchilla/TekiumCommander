using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Tekium.Commander.Core.Search;

/// <summary>
/// Text to find in files (docs/adr/0059), ready to use from many threads at once: each thread takes its own
/// <see cref="ContentScanner"/>. Plain text is a vectorized span search (<see cref="SearchValues{T}"/> when case is
/// ignored); a regular expression runs non-backtracking, so a hostile pattern cannot hang a search.
/// </summary>
internal sealed class ContentMatcher
{
    /// <summary>How much of an unfinished line a regular expression keeps between reads, in characters.</summary>
    internal const int LongestLine = 64 * 1024;

    private readonly string _text;
    private readonly SearchValues<string>? _ignoringCase;
    private readonly Regex? _regex;

    private ContentMatcher(ContentQuery query, SearchValues<string>? ignoringCase, Regex? regex)
    {
        Query = query;
        _text = query.Text;
        _ignoringCase = ignoringCase;
        _regex = regex;
    }

    public ContentQuery Query { get; }

    /// <summary>Characters kept from one read to the next, so a match split between them is still seen whole.</summary>
    internal int Carry => _regex is null ? _text.Length + 1 : LongestLine;

    internal bool IsRegex => _regex is not null;

    public static ContentMatcherResult Create(ContentQuery query)
    {
        if (string.IsNullOrEmpty(query.Text) || (query.Encodings & (SearchEncodings.Utf8 | SearchEncodings.Utf16 | SearchEncodings.Latin1)) == 0)
        {
            return new ContentPatternInvalid(null);
        }

        if (!query.Regex)
        {
            SearchValues<string>? ignoringCase = query.CaseSensitive ? null : SearchValues.Create([query.Text], StringComparison.OrdinalIgnoreCase);
            return new ContentMatcherReady(new ContentMatcher(query, ignoringCase, null));
        }

        RegexOptions options = RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
            | (query.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        try
        {
            return new ContentMatcherReady(new ContentMatcher(query, null, new Regex(query.Text, options)));
        }
        catch (ArgumentException e)
        {
            // Typed by the user: a pattern that does not parse is an answer to show, not a bug. Regex has no TryParse.
            return new ContentPatternInvalid(e.Message);
        }
        catch (NotSupportedException e)
        {
            // A construct non-backtracking matching cannot run (backreferences, lookarounds): said so, never run slowly.
            return new ContentPatternInvalid(e.Message);
        }
    }

    /// <summary>One per thread: it keeps the bytes and characters of the file being read.</summary>
    public ContentScanner CreateScanner()
    {
        SearchEncodings encodings = Query.Encodings;
        var lanes = new List<ScanLane>(3);
        if ((encodings & SearchEncodings.Utf8) != 0)
        {
            lanes.Add(new ScanLane(this, Encoding.UTF8));
        }

        if ((encodings & SearchEncodings.Utf16) != 0)
        {
            lanes.Add(new ScanLane(this, Encoding.Unicode));
        }

        if ((encodings & SearchEncodings.Latin1) != 0)
        {
            lanes.Add(new ScanLane(this, Encoding.Latin1));
        }

        return new ContentScanner([.. lanes]);
    }

    /// <summary>
    /// Whether <paramref name="window"/> holds the text. <paramref name="carried"/>: it starts with characters already
    /// searched, kept from the last read. <paramref name="final"/>: nothing comes after it.
    /// </summary>
    internal bool Matches(ReadOnlySpan<char> window, bool carried, bool final)
    {
        if (_regex is not null)
        {
            // Whole lines only, until the end: the rest of the last line comes with the next read.
            if (!final)
            {
                int end = window.LastIndexOf('\n');
                if (end < 0)
                {
                    return false;
                }

                window = window[..(end + 1)];
            }

            return _regex.IsMatch(window);
        }

        int offset = 0;
        while (offset < window.Length)
        {
            ReadOnlySpan<char> rest = window[offset..];
            int found = _ignoringCase is { } values ? rest.IndexOfAny(values) : rest.IndexOf(_text.AsSpan(), StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            int start = offset + found;
            int end = start + _text.Length;
            if (!Query.WholeWords)
            {
                return true;
            }

            // A match at the start of a carried window was judged with the last read.
            bool before = start == 0 ? !carried : !IsWordChar(window[start - 1]);
            if (start > 0 || !carried)
            {
                if (end == window.Length && !final)
                {
                    return false;   // what follows is not read yet; the match is carried with its first neighbour
                }

                if (before && (end == window.Length || !IsWordChar(window[end])))
                {
                    return true;
                }
            }

            offset = start + 1;
        }

        return false;
    }

    /// <summary>A regular expression over part of one line, too long to keep whole until it ends.</summary>
    internal bool MatchesLine(ReadOnlySpan<char> line) => _regex?.IsMatch(line) == true;

    /// <summary>
    /// The first match that starts at <paramref name="from"/> or after it, in a text that is whole (one line, one
    /// paragraph, one cell): what a viewer's Find next walks (docs/adr/0061). The text before <paramref name="from"/>
    /// still counts for word boundaries and anchors. A match of no characters ("a*" where there is no a) is no match,
    /// so searching on from a match always moves.
    /// </summary>
    internal bool TryFindNext(ReadOnlySpan<char> text, int from, out TextMatch match)
    {
        match = default;
        if (from < 0)
        {
            from = 0;
        }

        if (from >= text.Length)
        {
            return false;
        }

        if (_regex is not null)
        {
            foreach (ValueMatch found in _regex.EnumerateMatches(text, from))
            {
                if (found.Length > 0)
                {
                    match = new TextMatch(found.Index, found.Length);
                    return true;
                }
            }

            return false;
        }

        int offset = from;
        while (offset < text.Length)
        {
            ReadOnlySpan<char> rest = text[offset..];
            int found = _ignoringCase is { } values ? rest.IndexOfAny(values) : rest.IndexOf(_text.AsSpan(), StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            int start = offset + found;
            int end = start + _text.Length;
            if (!Query.WholeWords || ((start == 0 || !IsWordChar(text[start - 1])) && (end == text.Length || !IsWordChar(text[end]))))
            {
                match = new TextMatch(start, _text.Length);
                return true;
            }

            offset = start + 1;
        }

        return false;
    }

    /// <summary>
    /// The last match that starts before <paramref name="before"/>: Find previous. It walks forward from the start and
    /// keeps the last one: non-backtracking expressions cannot run right to left. The matches it walks do not overlap,
    /// so Find previous stops on the same ones Find next does.
    /// </summary>
    internal bool TryFindPrevious(ReadOnlySpan<char> text, int before, out TextMatch match)
    {
        match = default;
        bool any = false;
        int from = 0;
        while (TryFindNext(text, from, out TextMatch found) && found.Start < before)
        {
            match = found;
            any = true;
            from = found.Start + found.Length;   // as Find next walks: matches do not overlap
        }

        return any;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
