using System.Globalization;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// The text typed over a panel's rows to jump to a name, as in Finder and Explorer (docs/adr/0026). Keys typed within
/// <paramref name="pause"/> of each other add up; a longer pause starts over. Time comes in with every call: no clock.
/// </summary>
/// <param name="pause">How long after the last keystroke the text still counts.</param>
internal sealed class TypeAhead(TimeSpan pause)
{
    /// <summary>About what Finder and Explorer wait before a key starts a new search.</summary>
    public static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(1);

    private string _text = string.Empty;
    private TimeSpan _last;

    /// <summary>The prefix to look for and how; empty prefix when nothing is being typed.</summary>
    public TypeAheadQuery Query
    {
        get
        {
            int first = StringInfo.GetNextTextElementLength(_text);
            bool repeated = first > 0 && _text.Length > first && IsRepeated(_text.AsSpan(), first);
            return repeated ? new TypeAheadQuery(_text[..first], Cycle: true) : new TypeAheadQuery(_text, Cycle: false);
        }
    }

    /// <summary>Whether a search is under way at <paramref name="now"/>: some text, and no pause since the last key.</summary>
    public bool IsActive(TimeSpan now) => _text.Length > 0 && now - _last < pause;

    /// <summary>Adds <paramref name="typed"/>, starting over after a pause.</summary>
    /// <returns>
    /// False, and nothing changes, when it is empty, holds a control character, or would start a search with white
    /// space: Space marks a row when no search is under way, and its text must not start one.
    /// </returns>
    public bool Type(ReadOnlySpan<char> typed, TimeSpan now)
    {
        if (typed.IsEmpty)
        {
            return false;
        }

        foreach (char c in typed)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        bool active = IsActive(now);
        if (!active && char.IsWhiteSpace(typed[0]))
        {
            return false;
        }

        _text = active ? string.Concat(_text, typed) : typed.ToString();
        _last = now;
        return true;
    }

    /// <summary>Removes the last character as shown on screen (a whole text element), while a search is under way.</summary>
    /// <returns>False when no search is under way: the key is not for the search.</returns>
    public bool Backspace(TimeSpan now)
    {
        if (!IsActive(now))
        {
            _text = string.Empty;
            return false;
        }

        int last = 0;
        for (int at = 0; at < _text.Length;)
        {
            last = at;
            at += StringInfo.GetNextTextElementLength(_text.AsSpan(at));
        }

        _text = _text[..last];
        _last = now;
        return true;
    }

    /// <summary>Ends the search: Esc, a move, an open, a navigation.</summary>
    public void Clear() => _text = string.Empty;

    private static bool IsRepeated(ReadOnlySpan<char> text, int length)
    {
        if (text.Length % length != 0)
        {
            return false;
        }

        ReadOnlySpan<char> first = text[..length];
        for (int at = length; at < text.Length; at += length)
        {
            if (!text.Slice(at, length).SequenceEqual(first))
            {
                return false;
            }
        }

        return true;
    }
}
