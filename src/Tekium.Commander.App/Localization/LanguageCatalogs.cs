using System.Diagnostics;
using System.Globalization;
using Tekium.Commander.Core.Localization;

namespace Tekium.Commander.App.Localization;

/// <summary>
/// The lang/&lt;culture&gt;.po files next to the executable. Adding a language is dropping a file there: no rebuild
/// (CLAUDE.md, Estilo). Lookup walks the culture chain (es-MX, es) and ends in English, the compiled-in source.
/// </summary>
internal sealed class LanguageCatalogs(string directory)
{
    private const string Extension = ".po";

    public static LanguageCatalogs NextToExecutable() => new(Path.Join(AppContext.BaseDirectory, "lang"));

    /// <summary>Languages that can be selected: English plus every readable catalog, in file-name order.</summary>
    public IReadOnlyList<CultureInfo> Available()
    {
        var cultures = new List<CultureInfo> { CultureInfo.GetCultureInfo("en") };
        if (!Directory.Exists(directory))
        {
            return cultures;
        }

        string[] files = Directory.GetFiles(directory, "*" + Extension);
        Array.Sort(files, StringComparer.Ordinal);
        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (name != "en" && TryGetCulture(name, out CultureInfo? culture))
            {
                cultures.Add(culture);
            }
        }

        return cultures;
    }

    /// <summary>The most specific catalog for <paramref name="culture"/>, or null for English.</summary>
    public PoCatalog? Load(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        for (CultureInfo current = culture; current.Name.Length > 0; current = current.Parent)
        {
            if (current.TwoLetterISOLanguageName == "en" && current.Parent.Name.Length == 0)
            {
                return null;
            }

            string file = Path.Join(directory, current.Name + Extension);
            if (!File.Exists(file))
            {
                continue;
            }

            switch (PoParser.Parse(File.ReadAllText(file)))
            {
                case PoCatalog catalog:
                    return catalog;
                case PoMalformed malformed:
                    Trace.TraceWarning("strings: {0} line {1}: {2}", file, malformed.Line, malformed.Reason);
                    break;
            }
        }

        return null;
    }

    private static bool TryGetCulture(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CultureInfo? culture)
    {
        // GetCultureInfo(name, predefinedOnly: true) reports unknown names through CultureNotFoundException; check
        // against the known list instead, so a stray file is skipped without an exception.
        foreach (CultureInfo candidate in CultureInfo.GetCultures(CultureTypes.AllCultures))
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase) && candidate.Name.Length > 0)
            {
                culture = candidate;
                return true;
            }
        }

        culture = null;
        return false;
    }
}
