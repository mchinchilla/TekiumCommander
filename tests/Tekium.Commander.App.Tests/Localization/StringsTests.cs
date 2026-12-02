using System.Diagnostics;
using System.Globalization;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Localization;
using Xunit;

namespace Tekium.Commander.App.Tests.Localization;

public sealed class StringsTests
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    [Fact]
    public void EnglishIsTheDefault()
    {
        var strings = new Strings(Spanish);

        Assert.Equal("Name", strings.PanelColumnName);
        Assert.Equal("1 file", strings.StatusFiles(1));
        Assert.Equal("2 files", strings.StatusFiles(2));
    }

    [Fact]
    public void ShippedSpanishCatalogTranslatesEveryKey()
    {
        var strings = new Strings(Spanish);
        var listener = new RejectionListener();
        Trace.Listeners.Add(listener);
        try
        {
            strings.Use(Spanish, RepositoryCatalogs.Open().Load(Spanish));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Equal("Nombre", strings.PanelColumnName);
        Assert.Equal("1 archivo", strings.StatusFiles(1));
        Assert.Equal("1.234 archivos", strings.StatusFiles(1234).Replace(' ', '.'));
        Assert.Equal("El sistema no pudo leer esta carpeta (error 5).", strings.PanelErrorFailed(5));
        Assert.Empty(listener.Rejections);
    }

    [Fact]
    public void SpanishCatalogHasExactlyTheEnglishKeys()
    {
        static SortedSet<string> Keys(string file) =>
            [.. File.ReadLines(Path.Join(RepositoryCatalogs.Directory, file))
                .Where(line => line.StartsWith("msgctxt \"", StringComparison.Ordinal))
                .Select(line => line[9..^1])];

        Assert.Equal(Keys("en.po"), Keys("es.po"));
    }

    [Fact]
    public void RegionalCultureFallsBackToItsLanguage()
    {
        PoCatalog? catalog = RepositoryCatalogs.Open().Load(CultureInfo.GetCultureInfo("es-MX"));

        Assert.NotNull(catalog);
        Assert.Equal("es", catalog.Language);
    }

    [Fact]
    public void EnglishCulturesNeedNoCatalog() =>
        Assert.Null(RepositoryCatalogs.Open().Load(CultureInfo.GetCultureInfo("en-GB")));

    [Fact]
    public void ThreeFormLanguagesSelectByRule()
    {
        var strings = new Strings(Spanish);
        strings.Use(CultureInfo.GetCultureInfo("ru"), Catalog("""
            msgid ""
            msgstr "Plural-Forms: nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<10 || n%100>=20) ? 1 : 2);\n"

            msgctxt "status.files"
            msgid "{0} file"
            msgid_plural "{0} files"
            msgstr[0] "{0} файл"
            msgstr[1] "{0} файла"
            msgstr[2] "{0} файлов"
            """));

        Assert.Equal("1 файл", strings.StatusFiles(1));
        Assert.Equal("3 файла", strings.StatusFiles(3));
        Assert.Equal("11 файлов", strings.StatusFiles(11));
    }

    [Fact]
    public void PluralsTakeMoreArgumentsThanTheCount()
    {
        var strings = new Strings(CultureInfo.InvariantCulture);
        Assert.Equal("3 of 1,200 files", strings.ProgressFiles(1200, 3));
        Assert.Equal("0 of 1 file", strings.ProgressFiles(1, 0));

        strings.Use(CultureInfo.GetCultureInfo("ru"), Catalog("""
            msgid ""
            msgstr "Plural-Forms: nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<10 || n%100>=20) ? 1 : 2);\n"

            msgctxt "progress.files"
            msgid "{1} of {0} file"
            msgid_plural "{1} of {0} files"
            msgstr[0] "{1} из {0} файла"
            msgstr[1] "{1} из {0} файлов"
            msgstr[2] "{1} из {0} файлов"
            """));

        Assert.Equal("2 из 21 файла", strings.ProgressFiles(21, 2));
        Assert.Equal("2 из 5 файлов", strings.ProgressFiles(5, 2));
    }

    [Fact]
    public void BadTranslationsFallBackPerKey()
    {
        var strings = new Strings(Spanish);
        strings.Use(Spanish, Catalog("""
            msgctxt "panel.column.name"
            msgid "Name"
            msgstr "Nombre"

            msgctxt "panel.error.failed"
            msgid "The system could not read this folder (error {0})."
            msgstr "Error {1}"

            msgctxt "status.files"
            msgid "{0} file"
            msgid_plural "{0} files"
            msgstr[0] "{0} archivo"
            """));

        Assert.Equal("Nombre", strings.PanelColumnName);
        Assert.Equal("The system could not read this folder (error 7).", strings.PanelErrorFailed(7));
        Assert.Equal("2 files", strings.StatusFiles(2));
    }

    [Fact]
    public void SwitchingRaisesWholeObjectChange()
    {
        var strings = new Strings(Spanish);
        var names = new List<string?>();
        strings.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        strings.Use(Spanish, null);

        Assert.Equal([string.Empty], names);
        Assert.Same(Spanish, strings.Language);
    }

    private static PoCatalog Catalog(string text) => Assert.IsType<PoCatalog>(PoParser.Parse(text).Value);

    private sealed class RejectionListener : TraceListener
    {
        public List<string> Rejections { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            if (message?.Contains("rejected", StringComparison.Ordinal) == true)
            {
                Rejections.Add(message);
            }
        }

        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
            WriteLine(args is null ? format : string.Format(CultureInfo.InvariantCulture, format ?? string.Empty, args));
    }
}
