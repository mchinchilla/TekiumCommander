namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>
/// What a whole presentation may bring in: a master's shapes and text are read again for every slide on it, so a
/// limit per slide alone does not bound the deck (docs/adr/0040 §3). Once spent, the rest is left out and the
/// presentation says it is incomplete.
/// </summary>
internal sealed class ContentBudget(long maxElements, long maxCharacters)
{
    /// <summary>Elements across all slides: about 200 bytes each with their geometry, some 40 MB.</summary>
    internal const long DefaultElements = 200_000;

    /// <summary>Characters of text across all slides and notes: 16 MB.</summary>
    internal const long DefaultCharacters = 8_000_000;

    private long _elements = maxElements;
    private long _characters = maxCharacters;

    public ContentBudget()
        : this(DefaultElements, DefaultCharacters)
    {
    }

    /// <summary>Whether something was left out, for this budget or for another limit.</summary>
    public bool Truncated { get; private set; }

    /// <summary>Takes one element; false, and nothing taken, once the budget is spent.</summary>
    public bool TakeElement()
    {
        if (_elements <= 0)
        {
            Truncated = true;
            return false;
        }

        _elements--;
        return true;
    }

    /// <summary>Takes a run's characters; false, and nothing taken, once they do not fit.</summary>
    public bool TakeCharacters(int count)
    {
        if (count > _characters)
        {
            _characters = 0;
            Truncated = true;
            return false;
        }

        _characters -= count;
        return true;
    }

    /// <summary>Something was left out for another limit: the slides, a part too large.</summary>
    public void LeftOut() => Truncated = true;
}
