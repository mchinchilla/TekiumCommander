namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Name filter typed by the user: a glob when it contains <c>*</c> or <c>?</c> (<c>*.cs</c>), otherwise a substring
/// (<c>informe</c>). Case-insensitive with invariant simple case folding, so it behaves the same in every language.
/// </summary>
internal sealed class NamePattern
{
    private readonly string _text;
    private readonly bool _isGlob;

    private NamePattern(string text, bool isGlob)
    {
        _text = text;
        _isGlob = isGlob;
    }

    public static NamePattern All { get; } = new(string.Empty, false);

    public bool IsAll => _text.Length == 0;

    public static NamePattern Parse(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return pattern.Length == 0 ? All : new NamePattern(pattern, pattern.AsSpan().IndexOfAny('*', '?') >= 0);
    }

    public bool Matches(ReadOnlySpan<char> name)
    {
        if (IsAll)
        {
            return true;
        }

        return _isGlob
            ? GlobMatches(_text, name)
            : name.Contains(_text.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    public bool Matches(string name) => Matches(name.AsSpan());

    /// <summary>Iterative glob match with single-star backtracking: linear in practice, no recursion, no allocation.</summary>
    private static bool GlobMatches(ReadOnlySpan<char> pattern, ReadOnlySpan<char> name)
    {
        int p = 0, n = 0, starP = -1, starN = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || SameChar(pattern[p], name[n])))
            {
                p++;
                n++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                starP = p++;
                starN = n;
            }
            else if (starP >= 0)
            {
                p = starP + 1;
                n = ++starN;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    private static bool SameChar(char a, char b) => a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
}
