using System.Globalization;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Localization;
using Xunit;

namespace Tekium.Commander.App.Tests.Localization;

/// <summary>Which catalog a culture gets from lang/, the user's ahead of the bundled one (docs/adr/0025 §2).</summary>
public sealed class LanguageCatalogsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tekium-lang-" + Guid.NewGuid().ToString("N"));
    private readonly string _directory;
    private readonly string _user;

    public LanguageCatalogsTests()
    {
        _directory = Path.Combine(_root, "bundled");
        _user = Path.Combine(_root, "user");
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void TheUsersCatalogReplacesTheBundledOneOfItsCulture()
    {
        Write(_directory, "es", "Nombre");
        Write(_user, "es", "Nombre propio");

        PoCatalog? catalog = new LanguageCatalogs(_user, _directory).Load(CultureInfo.GetCultureInfo("es-ES"));

        Assert.Equal("Nombre propio", Name(catalog));
    }

    [Fact]
    public void AChosenLanguageWithACatalogWinsOverTheSystem()
    {
        Write(_directory, "es", "Nombre");
        Write(_directory, "fr", "Nom");

        (CultureInfo language, PoCatalog? catalog) = new LanguageCatalogs(_user, _directory).ForStartup("fr", Culture("es-MX"));

        Assert.Equal("fr", language.Name);
        Assert.Equal("Nom", Name(catalog));
    }

    [Fact]
    public void ChosenEnglishNeedsNoCatalog()
    {
        Write(_directory, "es", "Nombre");

        (CultureInfo language, PoCatalog? catalog) = new LanguageCatalogs(_user, _directory).ForStartup("en", Culture("es-MX"));

        Assert.Equal("en", language.Name);
        Assert.Null(catalog);
    }

    [Fact]
    public void AChosenLanguageWhoseCatalogIsGoneFollowsTheSystem()
    {
        Write(_directory, "es", "Nombre");

        (CultureInfo language, PoCatalog? catalog) = new LanguageCatalogs(_user, _directory).ForStartup("fr", Culture("es-MX"));

        Assert.Equal("es-MX", language.Name);
        Assert.Equal("Nombre", Name(catalog));
    }

    [Fact]
    public void NoChoiceFollowsTheSystem()
    {
        Write(_directory, "es", "Nombre");

        (CultureInfo language, PoCatalog? catalog) = new LanguageCatalogs(_user, _directory).ForStartup(null, Culture("es-MX"));

        Assert.Equal("es-MX", language.Name);
        Assert.Equal("Nombre", Name(catalog));
    }

    [Fact]
    public void ASystemLanguageWithoutACatalogIsShownAsEnglish()
    {
        (CultureInfo language, PoCatalog? catalog) = new LanguageCatalogs(_user, _directory).Resolve(Culture("fi-FI"));

        Assert.Equal("en", language.Name);
        Assert.Null(catalog);
    }

    private static CultureInfo Culture(string name) => CultureInfo.GetCultureInfo(name);

    [Fact]
    public void WithoutAUserCatalogTheBundledOneIsUsed()
    {
        Write(_directory, "es", "Nombre");

        PoCatalog? catalog = new LanguageCatalogs(_user, _directory).Load(CultureInfo.GetCultureInfo("es"));

        Assert.Equal("Nombre", Name(catalog));
    }

    [Fact]
    public void AMoreSpecificBundledCatalogWinsOverTheUsersLanguageCatalog()
    {
        // The culture chain comes first: es-MX in either place before es in either place.
        Write(_directory, "es-MX", "Nombre MX");
        Write(_user, "es", "Nombre propio");

        PoCatalog? catalog = new LanguageCatalogs(_user, _directory).Load(CultureInfo.GetCultureInfo("es-MX"));

        Assert.Equal("Nombre MX", Name(catalog));
    }

    [Fact]
    public void AMalformedUserCatalogFallsBackToTheBundledOne()
    {
        Directory.CreateDirectory(_user);
        File.WriteAllText(Path.Combine(_user, "es.po"), "msgctxt \"broken");
        Write(_directory, "es", "Nombre");

        PoCatalog? catalog = new LanguageCatalogs(_user, _directory).Load(CultureInfo.GetCultureInfo("es"));

        Assert.Equal("Nombre", Name(catalog));
    }

    [Fact]
    public void LanguagesFromBothPlacesAreListedOnce()
    {
        Write(_directory, "es", "Nombre");
        Write(_user, "es", "Nombre propio");
        Write(_user, "pt-BR", "Nome");

        IReadOnlyList<CultureInfo> available = new LanguageCatalogs(_user, _directory).Available();

        Assert.Equal(["en", "es", "pt-BR"], available.Select(culture => culture.Name));
    }

    [Fact]
    public void AMissingUserFolderIsNoProblem()
    {
        Write(_directory, "es", "Nombre");

        Assert.Equal(["en", "es"], new LanguageCatalogs(_user, _directory).Available().Select(culture => culture.Name));
    }

    [Fact]
    public void AMalformedRegionalCatalogFallsBackToItsLanguage()
    {
        File.WriteAllText(Path.Combine(_directory, "es-MX.po"), "msgctxt \"broken");
        File.WriteAllText(Path.Combine(_directory, "es.po"), """
            msgctxt "panel.column.name"
            msgid "Name"
            msgstr "Nombre"
            """);

        var catalogs = new LanguageCatalogs(_directory);

        Assert.NotNull(catalogs.Load(CultureInfo.GetCultureInfo("es-MX")));
    }

    [Fact]
    public void AMalformedCatalogWithNothingBehindItMeansEnglish()
    {
        File.WriteAllText(Path.Combine(_directory, "fr.po"), "msgctxt \"broken");

        Assert.Null(new LanguageCatalogs(_directory).Load(CultureInfo.GetCultureInfo("fr-FR")));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Write(string directory, string culture, string name)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, culture + ".po"), $$"""
            msgctxt "panel.column.name"
            msgid "Name"
            msgstr "{{name}}"
            """);
    }

    private static string? Name(PoCatalog? catalog) =>
        catalog is not null && catalog.TryGet("panel.column.name", out PoEntry entry) ? entry.Translations[0] : null;
}
