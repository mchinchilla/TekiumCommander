using System.Globalization;
using Tekium.Commander.App.Localization;
using Xunit;

namespace Tekium.Commander.App.Tests.Localization;

/// <summary>Which catalog a culture gets from lang/.</summary>
public sealed class LanguageCatalogsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tekium-lang-" + Guid.NewGuid().ToString("N"));

    public LanguageCatalogsTests() => Directory.CreateDirectory(_directory);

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

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
