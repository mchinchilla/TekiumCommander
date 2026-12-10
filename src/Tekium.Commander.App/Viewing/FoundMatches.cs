using Tekium.Commander.App.Localization;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// Every match of one search in a document held in memory (docs/adr/0061), in reading order, and which one is shown.
/// Find next and Find previous step through them and come round at either end.
/// </summary>
internal sealed class FoundMatches<T>(IReadOnlyList<T> matches)
{
    public int Count => matches.Count;

    /// <summary>The match shown, from 0; -1 before the first step.</summary>
    public int Current { get; private set; } = -1;

    public T this[int index] => matches[index];

    /// <summary>
    /// Goes to the next match or the previous one. The first step goes to <paramref name="first"/>, the index of the
    /// first match at or after the place in view, or to the one before it going back. Needs at least one match.
    /// </summary>
    /// <returns>Whether it came round from the other end.</returns>
    public bool Step(bool forward, int first)
    {
        int next = Current < 0 ? (forward ? first : first - 1) : Current + (forward ? 1 : -1);
        bool wrapped = next < 0 || next >= matches.Count;
        Current = next < 0 ? matches.Count - 1 : next >= matches.Count ? 0 : next;
        return wrapped;
    }

    /// <summary>The bar's words for where it is: "3 of 12", and whether it came round to get there.</summary>
    public string Position(Strings strings, bool wrapped, bool forward) =>
        !wrapped ? strings.ViewerFindPosition(Current + 1, Count)
        : forward ? strings.ViewerFindPositionWrappedStart(Current + 1, Count)
        : strings.ViewerFindPositionWrappedEnd(Current + 1, Count);
}
