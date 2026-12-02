namespace Tekium.Commander.Localization.Generator;

/// <summary>One entry of lang/en.po as the generator sees it.</summary>
internal sealed class SourceEntry
{
    public SourceEntry(string key, string text, string? plural, int line)
    {
        Key = key;
        Text = text;
        Plural = plural;
        Line = line;
    }

    public string Key { get; }

    public string Text { get; }

    /// <summary>English plural, or null.</summary>
    public string? Plural { get; }

    public int Line { get; }
}
