using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// What + and − mark or unmark (docs/adr/0050): one or more <see cref="NamePattern"/>s separated by <c>;</c>
/// (<c>*.jpg;*.png</c>), each trimmed. A name matches when any of them does. Matching allocates nothing.
/// </summary>
internal sealed class MarkPattern
{
    private readonly NamePattern[] _parts;

    private MarkPattern(NamePattern[] parts) => _parts = parts;

    /// <summary>
    /// False when nothing was typed but spaces and separators. Unlike the filter, where empty shows everything, an empty
    /// mark pattern means nothing: Enter on an emptied box must not mark the whole folder.
    /// </summary>
    public static bool TryParse(string text, [NotNullWhen(true)] out MarkPattern? pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = new List<NamePattern>();
        foreach (Range range in text.AsSpan().Split(';'))
        {
            ReadOnlySpan<char> part = text.AsSpan(range).Trim();
            if (part.Length > 0)
            {
                parts.Add(NamePattern.Parse(part.ToString()));
            }
        }

        pattern = parts.Count == 0 ? null : new MarkPattern([.. parts]);
        return pattern is not null;
    }

    public bool Matches(ReadOnlySpan<char> name)
    {
        foreach (NamePattern part in _parts)
        {
            if (part.Matches(name))
            {
                return true;
            }
        }

        return false;
    }

    public bool Matches(string name) => Matches(name.AsSpan());
}
