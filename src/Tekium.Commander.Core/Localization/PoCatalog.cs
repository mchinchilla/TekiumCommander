namespace Tekium.Commander.Core.Localization;

/// <summary>The translated, non-fuzzy entries of one .po file, by key.</summary>
internal sealed class PoCatalog(string? language, PluralRule pluralRule, Dictionary<string, PoEntry> entries)
{
    public string? Language { get; } = language;

    public PluralRule PluralRule { get; } = pluralRule;

    public int Count => entries.Count;

    public bool TryGet(string key, out PoEntry entry) => entries.TryGetValue(key, out entry);
}
