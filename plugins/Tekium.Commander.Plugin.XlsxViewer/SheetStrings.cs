namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>
/// The workbook's strings: the shared ones first, by their own index, then the text cells write in place (inline
/// strings, formula results, errors), each kept once.
/// </summary>
internal sealed class SheetStrings
{
    /// <summary>Past this many strings in place, a new one is kept again instead of looked up.</summary>
    private const int MaxIndexed = 1_000_000;

    private readonly List<string> _all;
    private readonly Dictionary<string, int> _added = new(StringComparer.Ordinal);

    public SheetStrings(List<string> shared)
    {
        _all = shared;
        Shared = shared.Count;
    }

    /// <summary>How many came from the shared strings part.</summary>
    public int Shared { get; }

    public IReadOnlyList<string> All => _all;

    public int Add(string text)
    {
        if (_added.TryGetValue(text, out int index))
        {
            return index;
        }

        index = _all.Count;
        _all.Add(text);
        if (_added.Count < MaxIndexed)
        {
            _added[text] = index;
        }

        return index;
    }
}
