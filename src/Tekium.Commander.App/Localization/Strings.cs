using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Tekium.Commander.Core.Localization;

namespace Tekium.Commander.App.Localization;

/// <summary>
/// Every user-visible text, one member per key of lang/en.po (the members are generated). Switching language swaps
/// the resolved table and raises a whole-object change, so compiled bindings refresh without restarting
/// (docs/adr/0010). A translation that is missing, has the wrong number of plural forms, or reads a format argument
/// the source does not provide falls back to English for that key alone.
/// </summary>
internal sealed partial class Strings : INotifyPropertyChanged
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private Resolved[] _resolved = [];

    /// <param name="formatting">Culture for numbers inside messages: the OS regional format, independent of the UI
    /// language (docs/adr/0009).</param>
    public Strings(CultureInfo formatting)
    {
        Formatting = formatting;
        Use(English, null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Culture for numbers inside messages.</summary>
    public CultureInfo Formatting { get; }

    /// <summary>The UI language currently shown.</summary>
    public CultureInfo Language { get; private set; } = English;

    /// <summary>Raised after a language switch, once every text is updated.</summary>
    public event EventHandler? LanguageChanged;

    /// <summary>Switches language. <paramref name="catalog"/> null means English, the source.</summary>
    public void Use(CultureInfo language, PoCatalog? catalog)
    {
        ArgumentNullException.ThrowIfNull(language);
        var resolved = new Resolved[s_sources.Length];
        int rejected = 0;
        for (int i = 0; i < s_sources.Length; i++)
        {
            resolved[i] = Resolve(s_sources[i], catalog, ref rejected);
        }

        if (rejected > 0)
        {
            Trace.TraceWarning("strings: {0} entries of '{1}' rejected, English used for them", rejected, language.Name);
        }

        _resolved = resolved;
        Language = language;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    private static Resolved Resolve(SourceEntry source, PoCatalog? catalog, ref int rejected)
    {
        var fallback = new Resolved(source.Plural is null ? [source.Text] : [source.Text, source.Plural], PluralRule.Germanic);
        if (catalog is null || !catalog.TryGet(source.Key, out PoEntry entry))
        {
            return fallback;
        }

        bool plural = source.Plural is not null;
        int expected = plural ? catalog.PluralRule.FormCount : 1;
        bool valid = entry.Translations.Length == expected
            && (entry.SourcePlural is not null) == plural
            && Array.TrueForAll(entry.Translations, t => FormatTemplate.IsCompatible(source.Plural ?? source.Text, t));
        if (!valid)
        {
            rejected++;
            return fallback;
        }

        return new Resolved(entry.Translations, plural ? catalog.PluralRule : PluralRule.Germanic);
    }

    private string Text(int index) => _resolved[index].Forms[0];

    private string Format(int index, params ReadOnlySpan<object?> arguments) =>
        string.Format(Formatting, _resolved[index].Forms[0], arguments);

    /// <summary>{0} is the count, which picks the plural form; further arguments follow it as {1}, {2}...</summary>
    private string Plural(int index, long count, params ReadOnlySpan<object?> extra)
    {
        Resolved resolved = _resolved[index];
        string template = resolved.Forms[resolved.Rule.Select(count)];
        // The count is shown grouped ("12,345 files"); templates write it as a plain {0}.
        string grouped = count.ToString("N0", Formatting);
        if (extra.IsEmpty)
        {
            return string.Format(Formatting, template, grouped);
        }

        var arguments = new object?[extra.Length + 1];
        arguments[0] = grouped;
        extra.CopyTo(arguments.AsSpan(1));
        return string.Format(Formatting, template, arguments);
    }

    private readonly record struct SourceEntry(string Key, string Text, string? Plural);

    private readonly record struct Resolved(string[] Forms, PluralRule Rule);
}
