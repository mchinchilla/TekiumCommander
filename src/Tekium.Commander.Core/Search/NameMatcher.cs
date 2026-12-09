using System.Text.RegularExpressions;
using Tekium.Commander.Core.Listing;

namespace Tekium.Commander.Core.Search;

/// <summary>
/// Which names a search keeps (docs/adr/0059), as Total Commander reads its "Search for" box: globs or plain text
/// separated by <c>;</c> (<c>*.zip;*.7z</c>), and after <c>|</c> what is left out (<c>*.cs | *Tests.cs</c>); empty,
/// <c>*</c> or <c>*.*</c> keeps everything, a name without a dot too, as there. Or a regular expression, anywhere in the name. Thread-safe; matching allocates nothing.
/// </summary>
internal sealed class NameMatcher
{
    private readonly MarkPattern? _include;
    private readonly MarkPattern? _exclude;
    private readonly Regex? _regex;

    private NameMatcher(MarkPattern? include, MarkPattern? exclude, Regex? regex)
    {
        _include = include;
        _exclude = exclude;
        _regex = regex;
    }

    /// <summary>Every name is kept: nothing to match.</summary>
    public bool IsAll => _include is null && _exclude is null && _regex is null;

    public static NameMatcherResult Create(string text, bool regex)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (regex)
        {
            try
            {
                return new NameMatcherReady(new NameMatcher(null, null, new Regex(
                    text, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)));
            }
            catch (ArgumentException e)
            {
                // Typed by the user: a pattern that does not parse is an answer to show, not a bug. Regex has no TryParse.
                return new NamePatternInvalid(e.Message);
            }
            catch (NotSupportedException e)
            {
                return new NamePatternInvalid(e.Message);
            }
        }

        int bar = text.IndexOf('|', StringComparison.Ordinal);
        string included = (bar < 0 ? text : text[..bar]).Trim();
        string excluded = bar < 0 ? string.Empty : text[(bar + 1)..];
        MarkPattern? include = included.Length == 0 || included is "*" or "*.*" || !MarkPattern.TryParse(included, out MarkPattern? parsed) ? null : parsed;
        MarkPattern? exclude = MarkPattern.TryParse(excluded, out MarkPattern? left) ? left : null;
        return new NameMatcherReady(new NameMatcher(include, exclude, null));
    }

    public bool Matches(ReadOnlySpan<char> name)
    {
        if (_regex is not null)
        {
            return _regex.IsMatch(name);
        }

        return (_include is null || _include.Matches(name)) && (_exclude is null || !_exclude.Matches(name));
    }

    public bool Matches(string name) => Matches(name.AsSpan());
}
