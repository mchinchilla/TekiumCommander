using System.Buffers.Binary;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Xunit;

namespace Tekium.Commander.Plugin.MarkdownViewer.Tests;

/// <summary>Recognizing Markdown and reading it into the formatted text the app lays out (docs/adr/0051).</summary>
public sealed class MarkdownFileViewerTests
{
    private readonly MarkdownFileViewer _viewer = new();

    [Theory]
    [InlineData("README.md")]
    [InlineData("notes.markdown")]
    [InlineData("CHANGELOG.MD")]
    [InlineData("guide.mkd")]
    public void TextNamedAsMarkdownIsMarkdown(string name) =>
        Assert.Equal(new Matched(MarkdownFileViewer.Confidence), Match(name, "# Hello"u8.ToArray()));

    [Fact]
    public void ItWinsOverTheTextViewerButNotOverASignature() =>
        Assert.InRange(MarkdownFileViewer.Confidence, 61, 89);

    [Fact]
    public void AnotherNameIsNot()
    {
        Assert.Equal(new NoMatch(), Match("notes.txt", "# Hello"u8.ToArray()));
        Assert.Equal(new NoMatch(), Match("component.mdx", "# Hello"u8.ToArray()));
    }

    [Fact]
    public void BinaryNamedAsMarkdownIsNot() => Assert.Equal(new NoMatch(), Match("fake.md", [0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 1]));

    [Fact]
    public void Utf16WithItsMarkIsText() =>
        Assert.Equal(new Matched(MarkdownFileViewer.Confidence), Match("wide.md", [0xFF, 0xFE, (byte)'#', 0, (byte)' ', 0, (byte)'a', 0]));

    [Fact]
    public void AFileLargerThanItParsesIsLeftToTheTextViewer() =>
        Assert.Equal(new NoMatch(), _viewer.Match(new ViewerProbe("huge.md", MarkdownFileViewer.MaxBytes + 1, "# a"u8.ToArray())));

    [Fact]
    public async Task HeadingsAreBoldAtTheirLevelAndEmphasisIsKept()
    {
        RichDocument document = await OpenAsync("# Title\n\n### Small\n\nSome **bold**, *italic*, ~~gone~~ and `code`.");

        Assert.Equal(MarkdownFileViewer.FormatName, document.FormatName);
        DocumentParagraph[] paragraphs = Paragraphs(document);
        Assert.Equal(1, paragraphs[0].HeadingLevel);
        Assert.Equal(RunStyle.Bold, paragraphs[0].Runs[0].Style);
        Assert.Equal(3, paragraphs[1].HeadingLevel);
        Assert.Equal("Some bold, italic, gone and code.", Text(paragraphs[2]));
        Assert.Contains(paragraphs[2].Runs, run => run is { Text: "bold", Style: RunStyle.Bold });
        Assert.Contains(paragraphs[2].Runs, run => run is { Text: "italic", Style: RunStyle.Italic });
        Assert.Contains(paragraphs[2].Runs, run => run is { Text: "gone", Style: RunStyle.Strikethrough });
        Assert.Contains(paragraphs[2].Runs, run => run is { Text: "code", Style: RunStyle.Monospace });
    }

    [Fact]
    public async Task LinksKeepTheirAddressAndBareOnesAreLinksToo()
    {
        RichDocument document = await OpenAsync("See [the docs](docs/guide.md) or https://example.com.");

        DocumentRun[] runs = [.. Paragraphs(document)[0].Runs];
        Assert.Contains(runs, run => run is { Text: "the docs", Link: "docs/guide.md" });
        Assert.Contains(runs, run => run is { Text: "https://example.com", Link: "https://example.com" });
    }

    [Fact]
    public async Task ASoftBreakIsASpaceAndAHardOneBreaksTheLine()
    {
        RichDocument document = await OpenAsync("one\ntwo  \nthree");

        Assert.Equal("one two\nthree", Text(Paragraphs(document)[0]));
    }

    [Fact]
    public async Task ListsAreNumberedFromTheirStartAndNestedOnesIndentOneLevel()
    {
        RichDocument document = await OpenAsync("3. three\n4. four\n   - inner\n     more of inner\n\n     second paragraph\n");

        DocumentParagraph[] paragraphs = Paragraphs(document);
        Assert.Equal(["3.", "4.", "◦", ""], paragraphs.Select(p => p.ListMarker));
        Assert.Equal([0, 0, 1, 1], paragraphs.Select(p => p.ListLevel));
        Assert.Equal("inner more of inner", Text(paragraphs[2]));
    }

    [Fact]
    public async Task ATaskListShowsItsBoxesAsMarkers()
    {
        RichDocument document = await OpenAsync("- [x] done\n- [ ] to do\n");

        DocumentParagraph[] paragraphs = Paragraphs(document);
        Assert.Equal(["☑", "☐"], paragraphs.Select(p => p.ListMarker));
        Assert.Equal("done", Text(paragraphs[0]));
    }

    [Fact]
    public async Task AQuoteIsGreyWithItsBarAndAnAlertNamesItsKind()
    {
        RichDocument document = await OpenAsync("> quoted\n\n> [!WARNING]\n> careful\n");

        DocumentParagraph[] paragraphs = Paragraphs(document);
        Assert.All(paragraphs, p => Assert.Equal("▎", p.ListMarker));
        Assert.All(paragraphs, p => Assert.NotNull(p.Runs[0].Color));
        Assert.Equal(["quoted", "WARNING", "careful"], paragraphs.Select(Text));
        Assert.Equal(RunStyle.Bold, paragraphs[1].Runs[0].Style);
    }

    [Fact]
    public async Task CodeIsAFramedMonospaceBlockInPartsWhenLong()
    {
        string lines = string.Join('\n', Enumerable.Range(1, 250).Select(i => $"line {i}"));
        RichDocument document = await OpenAsync($"```csharp\nvar x = 1;\n  indented\n```\n\n```\n{lines}\n```\n");

        DocumentTable[] tables = [.. document.Blocks.Select(b => b.Value).OfType<DocumentTable>()];
        Assert.All(tables, table => Assert.True(table.Borders));
        DocumentParagraph code = Assert.IsType<DocumentParagraph>(tables[0].Rows[0].Cells[0].Blocks[0].Value);
        Assert.Equal("var x = 1;\n  indented", Text(code));
        Assert.Equal(RunStyle.Monospace, code.Runs[0].Style);
        Assert.Equal(4, tables.Length);   // the short block, then 100, 100 and 50 lines: a framed block each
        Assert.All(tables, table => Assert.Single(table.Rows));
        Assert.StartsWith("line 101\n", Text(Assert.IsType<DocumentParagraph>(tables[2].Rows[0].Cells[0].Blocks[0].Value)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATableKeepsItsHeaderBoldAndItsColumnsAlignment()
    {
        RichDocument document = await OpenAsync("| Name | Size |\n|:-----|-----:|\n| a.txt | 3 |\n");

        DocumentTable table = Assert.IsType<DocumentTable>(Assert.Single(document.Blocks).Value);
        Assert.True(table.Borders);
        Assert.Equal(2, table.Rows.Count);
        DocumentParagraph header = Assert.IsType<DocumentParagraph>(table.Rows[0].Cells[0].Blocks[0].Value);
        DocumentParagraph size = Assert.IsType<DocumentParagraph>(table.Rows[1].Cells[1].Blocks[0].Value);
        Assert.Equal(RunStyle.Bold, header.Runs[0].Style);
        Assert.Equal(ParagraphAlignment.End, size.Alignment);
        Assert.Equal("3", Text(size));
    }

    [Fact]
    public async Task HtmlShowsItsTextWithoutTagsAndCommentsSayNothing()
    {
        RichDocument document = await OpenAsync("<!-- hidden -->\n\n<p align=\"center\">\n  <img src=\"logo.svg\" alt=\"Logo\">\n  <b>Bold&amp;more</b>\n</p>\n\nline<br>break\n");

        DocumentParagraph[] paragraphs = Paragraphs(document);
        Assert.Equal("Logo Bold&more", Text(paragraphs[0]));   // the source's line breaks are spaces, as in a browser
        Assert.Equal("line\nbreak", Text(paragraphs[1]));
    }

    [Fact]
    public async Task AnHtmlHeadingIsAHeadingAndAlignCenterCentres()
    {
        RichDocument document = await OpenAsync("<h1 align=\"center\">TekiumCommander</h1>\n\n<p align=\"center\"><b>Fast</b></p>\n");

        DocumentParagraph[] paragraphs = Paragraphs(document);
        Assert.Equal((1, ParagraphAlignment.Center, RunStyle.Bold), (paragraphs[0].HeadingLevel, paragraphs[0].Alignment, paragraphs[0].Runs[0].Style));
        Assert.Equal((0, ParagraphAlignment.Center), (paragraphs[1].HeadingLevel, paragraphs[1].Alignment));
    }

    [Fact]
    public async Task FrontMatterIsShownAsCodeAndARuleAsALine()
    {
        RichDocument document = await OpenAsync("---\ntitle: Notes\n---\n\nText\n\n***\n");

        DocumentTable front = Assert.IsType<DocumentTable>(document.Blocks[0].Value);
        Assert.Contains("title: Notes", Text(Assert.IsType<DocumentParagraph>(front.Rows[0].Cells[0].Blocks[0].Value)), StringComparison.Ordinal);
        DocumentParagraph rule = Assert.IsType<DocumentParagraph>(document.Blocks[^1].Value);
        Assert.Equal(ParagraphAlignment.Center, rule.Alignment);
    }

    [Fact]
    public async Task AParagraphStartingInHebrewOrArabicIsRightToLeft()
    {
        RichDocument document = await OpenAsync("שלום world\n\nhello עולם\n");

        Assert.Equal([true, false], Paragraphs(document).Select(p => p.RightToLeft));
    }

    [Fact]
    public async Task APictureBesideTheDocumentIsShownAtItsSize()
    {
        var provider = new BytesProvider(randomAccess: true);
        provider.Add("/docs/img/logo.png", Png(400, 200));
        RichDocument document = await OpenAsync("Before ![The logo](img/logo.png \"title\") after", provider);

        Assert.Equal("Before ", Text(Assert.IsType<DocumentParagraph>(document.Blocks[0].Value)));
        DocumentImage picture = Assert.IsType<DocumentImage>(document.Blocks[1].Value);
        Assert.Equal(ImageEncoding.Png, picture.Encoding);
        Assert.Equal((400, 200), (picture.PixelWidth, picture.PixelHeight));
        Assert.Equal((300, 150), (picture.Width, picture.Height));
        Assert.Equal("after", Text(Assert.IsType<DocumentParagraph>(document.Blocks[2].Value)));
        Assert.Equal(0, provider.OpenHandles);
    }

    [Fact]
    public async Task APictureNotShownLeavesItsDescriptionAndTheWebIsNeverRead()
    {
        var provider = new BytesProvider(randomAccess: false);
        provider.Add("/docs/badge.svg", "<svg/>"u8.ToArray());
        RichDocument document = await OpenAsync("![Build](https://ci.example/badge.svg) ![Missing](nope.png) ![Vector](badge.svg)", provider);

        Assert.Equal("Build Missing Vector", Text(Assert.Single(Paragraphs(document))));
        Assert.Equal(2, provider.Opens);   // the document and badge.svg: nope.png is not there, the web is never asked
    }

    [Fact]
    public async Task NestingTooDeepForMarkdigShowsTheSourceNotACrash()
    {
        // Markdig refuses it rather than overflow the stack; the file showed as text before this viewer, and still does.
        string deep = new string('>', 50_000) + " deep";
        RichDocument document = await OpenAsync(deep + "\nnext");

        DocumentTable source = Assert.IsType<DocumentTable>(Assert.Single(document.Blocks).Value);
        DocumentParagraph text = Assert.IsType<DocumentParagraph>(source.Rows[0].Cells[0].Blocks[0].Value);
        Assert.Equal(deep + "\nnext", Text(text));
        Assert.Equal(RunStyle.Monospace, text.Runs[0].Style);
    }

    [Fact]
    public async Task QuotesNestedPastTheWritersDepthShowTheirSource()
    {
        // 100 levels: Markdig reads them; past 64 the writer shows the rest as written instead of going deeper.
        RichDocument document = await OpenAsync(new string('>', 100) + " deep");

        Assert.EndsWith("> deep", Text(Assert.Single(Paragraphs(document))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFolderOrAFileTooLargeNamedAsAPictureIsNeverRead()
    {
        var provider = new BytesProvider(randomAccess: true);
        provider.Add("/docs/big.png", new byte[33 * 1024 * 1024]);
        RichDocument document = await OpenAsync("![Big](big.png)", provider);

        Assert.Equal("Big", Text(Assert.Single(Paragraphs(document))));
        Assert.Equal(1, provider.Opens);   // only the document
    }

    [Fact]
    public async Task EmphasisNestedTensOfThousandsDeepIsRead()
    {
        // Markdig does not limit how deep emphasis nests: walked recursively, this would overflow the stack and close the app.
        RichDocument document = await OpenAsync(new string('*', 50_000) + "x" + new string('*', 50_000));

        Assert.Contains("x", Text(Assert.Single(Paragraphs(document))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LegacyBytesAreReadAsWindows1252AndAMarkIsSkipped()
    {
        RichDocument legacy = await OpenAsync([(byte)'a', 0xF1, (byte)'o', 0x93, (byte)'x', 0x94]);
        RichDocument marked = await OpenAsync([0xEF, 0xBB, 0xBF, .. "año"u8]);

        Assert.Equal("año“x”", Text(Paragraphs(legacy)[0]));
        Assert.Equal("año", Text(Paragraphs(marked)[0]));
    }

    [Fact]
    public async Task TheRepositorysOwnMarkdownAllOpens()
    {
        string root = Repository();
        string[] files = [.. Directory.GetFiles(Path.Combine(root, "docs", "adr"), "*.md"), Path.Combine(root, "PLAN.md"), Path.Combine(root, "README.md"), Path.Combine(root, "README.es.md"), Path.Combine(root, "CLAUDE.md")];
        foreach (string file in files)
        {
            var provider = new BytesProvider(randomAccess: true);
            OpenViewResult result = await OpenResultAsync(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken), provider);
            RichDocument document = Assert.IsType<RichTextView>(result.Value).Document;
            Assert.NotEmpty(document.Blocks);
        }
    }

    /// <summary>
    /// A collection expression given to an <c>IReadOnlyList</c> makes the compiler emit a list type into the plugin; an
    /// instance of it in the app's document keeps the plugin's context alive after unloading (docs/adr/0051).
    /// </summary>
    [Fact]
    public void ThePluginDefinesNoListTypeOfItsOwn() =>
        Assert.DoesNotContain(typeof(MarkdownFileViewer).Assembly.GetTypes(), type => type.Name.StartsWith("<>z__", StringComparison.Ordinal));

    private ViewerMatch Match(string name, byte[] content) => _viewer.Match(new ViewerProbe(name, content.Length, content));

    private Task<RichDocument> OpenAsync(string markdown, BytesProvider? provider = null) => OpenAsync(Encoding.UTF8.GetBytes(markdown), provider);

    private async Task<RichDocument> OpenAsync(byte[] content, BytesProvider? provider = null) =>
        Assert.IsType<RichTextView>((await OpenResultAsync(content, provider)).Value).Document;

    private Task<OpenViewResult> OpenResultAsync(string markdown) => OpenResultAsync(Encoding.UTF8.GetBytes(markdown), null);

    private async Task<OpenViewResult> OpenResultAsync(byte[] content, BytesProvider? provider)
    {
        provider ??= new BytesProvider(randomAccess: true);
        VfsPath path = provider.Add("/docs/readme.md", content);
        var probe = new ViewerProbe("readme.md", content.Length, content.AsMemory(0, Math.Min(content.Length, ViewerProbe.HeadLength)));
        return await _viewer.OpenAsync(new ViewerSource(provider, path, probe), TestContext.Current.CancellationToken);
    }

    private static DocumentParagraph[] Paragraphs(RichDocument document) => [.. document.Blocks.Select(b => b.Value).OfType<DocumentParagraph>()];

    private static string Text(DocumentParagraph paragraph) => string.Concat(paragraph.Runs.Select(run => run.Text));

    /// <summary>Just a PNG's signature and header: the plugin reads the size, the app decodes the rest.</summary>
    private static byte[] Png(int width, int height)
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 0, 0, 0, 0, 0, 8, 6, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), height);
        return png;
    }

    private static string Repository()
    {
        string? folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "TekiumCommander.slnx")))
        {
            folder = Path.GetDirectoryName(folder);
        }

        return folder ?? throw new InvalidOperationException("Not inside the repository.");
    }
}
