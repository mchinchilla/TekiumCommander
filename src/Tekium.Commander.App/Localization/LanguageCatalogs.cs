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

            // An expression, not a statement: only switch expressions are checked for exhaustiveness (invariant 14).
            // The cases are classes, so the compiler also asks for null (a default union): a parser bug.
            // CA1508 claims the first arm always matches; its flow analysis predates unions with class cases, and a
            // malformed catalog does take the second arm (LanguageCatalogsTests).
#pragma warning disable CA1508
            (bool parsed, PoCatalog? loaded) = PoParser.Parse(File.ReadAllText(file)) switch
            {
                PoCatalog catalog => (true, catalog),
                PoMalformed malformed => (false, Skip(file, malformed)),
                null => throw new InvalidOperationException("The parser returned no result."),
            };
#pragma warning restore CA1508
            if (parsed)
            {
                return loaded;
            }
        }

        return null;
    }

    /// <summary>A malformed catalog is skipped for the next fallback culture; logged, never shown (invariant 11).</summary>
    private static PoCatalog? Skip(string file, PoMalformed malformed)
    {
        Trace.TraceWarning("strings: {0} line {1}: {2}", file, malformed.Line, malformed.Reason);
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
