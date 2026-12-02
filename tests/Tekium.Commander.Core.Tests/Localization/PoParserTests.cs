using Tekium.Commander.Core.Localization;
using Xunit;

namespace Tekium.Commander.Core.Tests.Localization;

public sealed class PoParserTests
{
    private const string Spanish = """
        # Spanish catalog
        msgid ""
        msgstr ""
        "Language: es\n"
        "Plural-Forms: nplurals=2; plural=(n != 1);\n"

        #. Column header
        msgctxt "panel.column.name"
        msgid "Name"
        msgstr "Nombre"

        msgctxt "status.files"
        msgid "{0} file"
        msgid_plural "{0} files"
        msgstr[0] "{0} archivo"
        msgstr[1] "{0} archivos"

        msgctxt "multi.line"
        msgid ""
        "Hello "
        "world"
        msgstr ""
        "Hola "
        "\"mundo\"\n"

        #, fuzzy
        msgctxt "fuzzy.entry"
        msgid "Draft"
        msgstr "Borrador"

        msgctxt "untranslated"
        msgid "Pending"
        msgstr ""
        """;

    [Fact]
    public void ReadsEntriesByContext()
    {
        PoCatalog catalog = Parse(Spanish);

        Assert.True(catalog.TryGet("panel.column.name", out PoEntry entry));
        Assert.Equal("Name", entry.Source);
        Assert.Equal(["Nombre"], entry.Translations);
    }

    [Fact]
    public void ReadsPluralEntries()
    {
        PoCatalog catalog = Parse(Spanish);

        Assert.True(catalog.TryGet("status.files", out PoEntry entry));
        Assert.Equal("{0} files", entry.SourcePlural);
        Assert.Equal(["{0} archivo", "{0} archivos"], entry.Translations);
    }

    [Fact]
    public void JoinsContinuationLinesAndUnescapes()
    {
        Assert.True(Parse(Spanish).TryGet("multi.line", out PoEntry entry));
        Assert.Equal("Hello world", entry.Source);
        Assert.Equal(["Hola \"mundo\"\n"], entry.Translations);
    }

    [Fact]
    public void SkipsFuzzyAndUntranslatedEntries()
    {
        PoCatalog catalog = Parse(Spanish);

        Assert.False(catalog.TryGet("fuzzy.entry", out _));
        Assert.False(catalog.TryGet("untranslated", out _));
    }

    [Fact]
    public void ReadsThePluralRuleFromTheHeader()
    {
        PoCatalog catalog = Parse(Spanish);

        Assert.Equal(2, catalog.PluralRule.FormCount);
        Assert.Equal("es", catalog.Language);
    }

    [Fact]
    public void MissingPluralHeaderFallsBackToGermanic()
    {
        PoCatalog catalog = Parse("msgctxt \"k\"\nmsgid \"a\"\nmsgstr \"b\"\n");

        Assert.Same(PluralRule.Germanic, catalog.PluralRule);
    }

    [Theory]
    [InlineData("msgid \"unterminated\nmsgstr \"x\"")]
    [InlineData("msgctxt \"k\"\nmsgid \"a\"\nmsgstr[x] \"b\"")]
    [InlineData("bogus line")]
    public void MalformedFilesReportTheLine(string text)
    {
        PoParseResult result = PoParser.Parse(text);

        PoMalformed malformed = Assert.IsType<PoMalformed>(result.Value);
        Assert.True(malformed.Line >= 1);
    }

    private static PoCatalog Parse(string text) => Assert.IsType<PoCatalog>(PoParser.Parse(text).Value);
}
