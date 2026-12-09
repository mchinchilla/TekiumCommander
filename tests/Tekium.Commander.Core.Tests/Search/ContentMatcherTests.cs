using System.Text;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.Core.Tests.Search;

/// <summary>
/// Finding text in a file's bytes (docs/adr/0059): fed in pieces, as read, so a match split between two reads still
/// counts; in UTF-8, UTF-16 or Latin-1; by case or not, whole words, or a regular expression line by line.
/// </summary>
public sealed class ContentMatcherTests
{
    private static ContentMatcher Matcher(string text, bool caseSensitive = false, bool wholeWords = false, bool regex = false, SearchEncodings encodings = SearchEncodings.Utf8) =>
        ContentMatcher.Create(new ContentQuery(text, caseSensitive, wholeWords, regex, encodings)) switch
        {
            ContentMatcherReady ready => ready.Matcher,
            ContentPatternInvalid invalid => throw new InvalidOperationException(invalid.Reason),
        };

    /// <summary>Feeds <paramref name="bytes"/> <paramref name="piece"/> at a time, as a file read in reads that small.</summary>
    private static bool Finds(ContentMatcher matcher, byte[] bytes, int piece)
    {
        ContentScanner scanner = matcher.CreateScanner();
        scanner.Reset();
        for (int at = 0; at < bytes.Length; at += piece)
        {
            if (scanner.Push(bytes.AsSpan(at, Math.Min(piece, bytes.Length - at))))
            {
                return true;
            }
        }

        return scanner.Finish();
    }

    private static bool Finds(ContentMatcher matcher, string text, int piece = 4096) => Finds(matcher, Encoding.UTF8.GetBytes(text), piece);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(4096)]
    public void AMatchSplitBetweenReadsIsFound(int piece)
    {
        ContentMatcher matcher = Matcher("needle");

        Assert.True(Finds(matcher, "hay hay hay needle hay", piece));
        Assert.False(Finds(matcher, "hay hay hay needl hay", piece));
    }

    [Fact]
    public void CaseIsIgnoredUnlessAsked()
    {
        Assert.True(Finds(Matcher("Informe"), "el INFORME final"));
        Assert.False(Finds(Matcher("Informe", caseSensitive: true), "el INFORME final"));
        Assert.True(Finds(Matcher("Informe", caseSensitive: true), "el Informe final"));
    }

    [Fact]
    public void ACharacterSplitInTheMiddleOfItsBytesStillMatches()
    {
        ContentMatcher matcher = Matcher("año");

        Assert.True(Finds(matcher, "feliz año nuevo", 1));
        Assert.True(Finds(matcher, "FELIZ AÑO NUEVO", 1));
    }

    [Theory]
    [InlineData("the cat sat", true)]
    [InlineData("cat", true)]
    [InlineData("concatenate", false)]
    [InlineData("cats and dogs", false)]
    [InlineData("a cat_x", false)]
    [InlineData("(cat)", true)]
    public void WholeWordsMatchOnlyBetweenNonWordCharacters(string text, bool found)
    {
        Assert.Equal(found, Finds(Matcher("cat", wholeWords: true), text, 1));
        Assert.Equal(found, Finds(Matcher("cat", wholeWords: true), text));
    }

    [Fact]
    public void AWholeWordLaterInTheFileIsFoundAfterAPartOne() =>
        Assert.True(Finds(Matcher("cat", wholeWords: true), "concatenate then cat", 3));

    [Fact]
    public void UnicodeTextIsFoundInUtf16AndAnsiInLatin1()
    {
        byte[] utf16 = Encoding.Unicode.GetBytes("prefix año suffix");
        byte[] latin1 = Encoding.Latin1.GetBytes("prefix año suffix");

        Assert.False(Finds(Matcher("año"), utf16, 5));
        Assert.True(Finds(Matcher("año", encodings: SearchEncodings.Utf16), utf16, 5));
        Assert.True(Finds(Matcher("año", encodings: SearchEncodings.Utf8 | SearchEncodings.Utf16), utf16, 5));
        Assert.False(Finds(Matcher("año"), latin1, 3));
        Assert.True(Finds(Matcher("año", encodings: SearchEncodings.Latin1), latin1, 3));
    }

    [Fact]
    public void ARegularExpressionMatchesWithinALineAcrossReads()
    {
        ContentMatcher matcher = Matcher(@"version\s*=\s*\d+\.\d+", regex: true);

        Assert.True(Finds(matcher, "name = x\nversion = 12.4\nend", 2));
        Assert.False(Finds(matcher, "name = x\nversion = beta\nend", 2));
    }

    [Fact]
    public void ARegularExpressionIgnoresCaseUnlessAsked()
    {
        Assert.True(Finds(Matcher("^error:", regex: true), "ok\nERROR: disk\n"));
        Assert.False(Finds(Matcher("^error:", regex: true, caseSensitive: true), "ok\nERROR: disk\n"));
    }

    [Fact]
    public void AnInvalidRegularExpressionIsAnswerNotAnException() =>
        Assert.IsType<ContentPatternInvalid>(ContentMatcher.Create(new ContentQuery("(unclosed", false, false, true, SearchEncodings.Utf8)).Value);

    [Fact]
    public void EmptyTextOrNoEncodingIsInvalid()
    {
        Assert.IsType<ContentPatternInvalid>(ContentMatcher.Create(new ContentQuery(string.Empty, false, false, false, SearchEncodings.Utf8)).Value);
        Assert.IsType<ContentPatternInvalid>(ContentMatcher.Create(new ContentQuery("x", false, false, false, SearchEncodings.None)).Value);
    }

    [Fact]
    public void AScannerIsReusedFileAfterFile()
    {
        ContentScanner scanner = Matcher("needle").CreateScanner();
        scanner.Reset();
        Assert.False(scanner.Push("nee"u8));
        scanner.Reset();
        Assert.False(scanner.Push("dle"u8));
        Assert.False(scanner.Finish());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_000)]
    public void ARegularExpressionSeesTheWholeOfALineLongerThanWhatIsKept(int at)
    {
        // Minified files: one line far longer than the 64 K characters kept between reads.
        string line = new string('a', at) + "needle" + new string('b', 200_000 - at);

        Assert.True(Finds(Matcher("needle", regex: true), line, 4096));
        Assert.True(Finds(Matcher("needle", regex: true), line + "\nend", 65536));
    }

    [Fact]
    public void ALongFileWithTheTextAtTheEndIsFound()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 20_000; i++)
        {
            text.Append("lorem ipsum dolor sit amet ");
        }

        text.Append("needle");
        Assert.True(Finds(Matcher("needle"), text.ToString(), 65536));
        Assert.True(Finds(Matcher("needle", wholeWords: true), text.ToString(), 65536));
    }
}
