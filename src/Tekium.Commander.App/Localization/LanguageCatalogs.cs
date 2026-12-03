using System.Diagnostics;
using System.Globalization;
using Tekium.Commander.Core.Localization;

namespace Tekium.Commander.App.Localization;

/// <summary>
/// The &lt;culture&gt;.po files in one or more folders, earlier folders first: the user's lang/ ahead of the one next to
/// the executable, which is read-only once installed (docs/adr/0025 §2). Adding a language is dropping a file there: no
/// rebuild (CLAUDE.md, Estilo). Lookup walks the culture chain (es-MX, es), each culture in every folder before the
/// next, and ends in English, the compiled-in source.
/// </summary>
internal sealed class LanguageCatalogs
{
    private const string Extension = ".po";

    private readonly string[] _directories;

    /// <param name="directories">Where catalogs are looked for, the one that wins first; missing folders are skipped.</param>
    public LanguageCatalogs(params string[] directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        _directories = directories;
    }

    /// <summary>The user's lang/ under <paramref name="dataDirectory"/>, then the one next to the executable.</summary>
    public static LanguageCatalogs ForUser(string dataDirectory) =>
        new(Path.Join(dataDirectory, "lang"), Path.Join(AppContext.BaseDirectory, "lang"));

    /// <summary>
    /// What to show for <paramref name="requested"/>: itself with its catalog (found along its chain, es-MX then es),
    /// itself when it is English, or English when no catalog exists for it.
    /// </summary>
    public (CultureInfo Language, PoCatalog? Catalog) Resolve(CultureInfo requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        PoCatalog? catalog = Load(requested);
        return catalog is not null || IsEnglish(requested) ? (requested, catalog) : (English, null);
    }

    /// <summary>
    /// The language at startup (docs/adr/0029): the one the user picked, if it is English or still has a catalog;
    /// otherwise the system's, as before there was a choice.
    /// </summary>
    /// <param name="chosen">The saved choice, a culture name already checked as a language tag; null follows the system.</param>
    /// <param name="system">The OS UI language.</param>
    public (CultureInfo Language, PoCatalog? Catalog) ForStartup(string? chosen, CultureInfo system)
    {
        if (chosen is not null)
        {
            var culture = CultureInfo.GetCultureInfo(chosen);
            PoCatalog? catalog = Load(culture);
            if (catalog is not null || IsEnglish(culture))
            {
                return (culture, catalog);
            }

            Trace.TraceWarning("strings: chosen language '{0}' has no catalog, the system's is used", chosen);
        }

        return Resolve(system);
    }

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private static bool IsEnglish(CultureInfo culture) => culture.TwoLetterISOLanguageName == "en";

    /// <summary>Languages that can be selected: English plus every readable catalog, in file-name order.</summary>
    public IReadOnlyList<CultureInfo> Available()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string directory in _directories)
        {
            if (Directory.Exists(directory))
            {
                foreach (string file in Directory.GetFiles(directory, "*" + Extension))
                {
                    names.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
        }

        var cultures = new List<CultureInfo> { CultureInfo.GetCultureInfo("en") };
        foreach (string name in names)
        {
            if (name != "en" && TryGetCulture(name, out CultureInfo? culture) && !cultures.Contains(culture))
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

            foreach (string directory in _directories)
            {
                if (Read(Path.Join(directory, current.Name + Extension)) is { } catalog)
                {
                    return catalog;
                }
            }
        }

        return null;
    }

    /// <summary>The catalog in <paramref name="file"/>; null when there is none or it is malformed.</summary>
    private static PoCatalog? Read(string file)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        // An expression, not a statement: only switch expressions are checked for exhaustiveness (invariant 14).
        // The cases are classes, so the compiler also asks for null (a default union): a parser bug.
        // CA1508 claims the first arm always matches; its flow analysis predates unions with class cases, and a
        // malformed catalog does take the second arm (LanguageCatalogsTests).
#pragma warning disable CA1508
        return PoParser.Parse(File.ReadAllText(file)) switch
        {
            PoCatalog catalog => catalog,
            PoMalformed malformed => Skip(file, malformed),
            null => throw new InvalidOperationException("The parser returned no result."),
        };
#pragma warning restore CA1508
    }

    /// <summary>A malformed catalog is skipped for the next folder or fallback culture; logged, never shown (invariant 11).</summary>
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
