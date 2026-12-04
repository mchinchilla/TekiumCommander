using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.PdfViewer.Tests;

/// <summary>Recognizing PDFs, opening them through any handle, and drawing pages with PDFium (docs/adr/0037).</summary>
public sealed class PdfFileViewerTests
{
    // In memory order, BGRA.
    private static readonly (int B, int G, int R, int A) Blue = (255, 0, 0, 255);
    private static readonly (int B, int G, int R, int A) Red = (0, 0, 255, 255);

    private readonly PdfFileViewer _viewer = new();

    [Fact]
    public void TheHeaderMakesAPdfWhateverTheName() =>
        Assert.Equal(new Matched(PdfFileViewer.Signature), Match("data.bin", "%PDF-1.7\n"u8.ToArray()));

    [Fact]
    public void AHeaderAfterSomeJunkIsLessSureThanText() =>
        Assert.Equal(new Matched(PdfFileViewer.LateHeader), Match("data.bin", "junk before it\r\n%PDF-1.4\n"u8.ToArray()));

    [Fact]
    public void TheNameDoesNotMakeAPdf() => Assert.Equal(new NoMatch(), Match("report.pdf", "hello"u8.ToArray()));

    [Fact]
    public void AHeaderPastTheFirstKilobyteIsNotAPdf() =>
        Assert.Equal(new NoMatch(), Match("late.pdf", [.. new byte[1100], .. "%PDF-1.4"u8]));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PagesComeWithTheirSizesUpright(bool randomAccess)
    {
        byte[] pdf = PdfBytes.Pages((612, 792, 0), (842, 595, 0), (200, 100, 90));

        await using IPageDocument document = await OpenAsync(pdf, randomAccess);

        Assert.Equal("PDF", document.FormatName);
        Assert.Equal(pdf.Length, document.Length);
        Assert.Equal([new PageSize(612, 792), new PageSize(842, 595), new PageSize(100, 200)], document.Pages);
    }

    [Fact]
    public async Task APageIsDrawnOnItsPixels()
    {
        await using IPageDocument document = await OpenAsync(PdfBytes.Pages((200, 100, 0)), randomAccess: true);
        byte[] pixels = new byte[200 * 100 * 4];

        Assert.IsType<PageRendered>((await document.RenderAsync(0, 200, 100, pixels, CancellationToken.None)).Value);

        Assert.Equal(Blue, Pixel(pixels, 200, 50, 50));
        Assert.Equal(Red, Pixel(pixels, 200, 150, 50));
    }

    [Fact]
    public async Task ARotatedPageIsDrawnUpright()
    {
        // /Rotate 90 turns the page a quarter clockwise: its left half (blue) ends on top.
        await using IPageDocument document = await OpenAsync(PdfBytes.Pages((200, 100, 90)), randomAccess: true);
        byte[] pixels = new byte[100 * 200 * 4];

        await document.RenderAsync(0, 100, 200, pixels, CancellationToken.None);

        Assert.Equal(Blue, Pixel(pixels, 100, 50, 50));
        Assert.Equal(Red, Pixel(pixels, 100, 50, 150));
    }

    [Fact]
    public async Task APasswordProtectedPdfIsEncrypted()
    {
        byte[] pdf = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "locked.pdf"), TestContext.Current.CancellationToken);

        OpenViewResult result = await OpenResultAsync(pdf, randomAccess: true);

        Assert.Equal(UnreadableReason.Encrypted, Assert.IsType<Unreadable>(result.Value).Reason);
    }

    [Fact]
    public async Task AFileWithTheHeaderAndNothingElseIsDamaged()
    {
        OpenViewResult result = await OpenResultAsync("%PDF-1.4\n%garbage"u8.ToArray(), randomAccess: false);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>(result.Value).Reason);
    }

    [Fact]
    public async Task TheFileIsClosedOnceReadAndRenderingAfterDisposeIsRefused()
    {
        var provider = new BytesProvider(randomAccess: false);
        byte[] pdf = PdfBytes.Pages((100, 100, 0));
        VfsPath path = provider.Add("/a.pdf", pdf);
        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(pdf)), CancellationToken.None);
        IPageDocument document = Assert.IsType<PageView>(result.Value).Document;
        Assert.Equal(0, provider.OpenHandles);   // held in memory: the provider's handle is already back

        await document.DisposeAsync();

        Assert.IsType<Abstractions.Listing.Cancelled>((await document.RenderAsync(0, 10, 10, new byte[400], CancellationToken.None)).Value);
    }

    [Fact]
    public async Task ManyDrawsFromManyThreadsAreSerialized()
    {
        await using IPageDocument document = await OpenAsync(PdfBytes.Pages((300, 300, 0), (300, 300, 0)), randomAccess: true);

        PageRenderResult[] results = await Task.WhenAll(Enumerable.Range(0, 32).Select(i => Task.Run(async () =>
            await document.RenderAsync(i % 2, 120, 120, new byte[120 * 120 * 4], CancellationToken.None))));

        Assert.All(results, result => Assert.IsType<PageRendered>(result.Value));
    }

    private static (int B, int G, int R, int A) Pixel(byte[] pixels, int width, int x, int y)
    {
        int at = ((y * width) + x) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]);
    }

    private static ViewerProbe Probe(byte[] data) => new("file", data.Length, data.AsMemory(0, Math.Min(data.Length, ViewerProbe.HeadLength)));

    private object? Match(string name, byte[] data) =>
        _viewer.Match(new ViewerProbe(name, data.Length, data.AsMemory(0, Math.Min(data.Length, ViewerProbe.HeadLength)))).Value;

    private async Task<OpenViewResult> OpenResultAsync(byte[] data, bool randomAccess)
    {
        var provider = new BytesProvider(randomAccess);
        VfsPath path = provider.Add("/file.pdf", data);
        return await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(data)), CancellationToken.None);
    }

    private async Task<IPageDocument> OpenAsync(byte[] data, bool randomAccess) =>
        Assert.IsType<PageView>((await OpenResultAsync(data, randomAccess)).Value).Document;
}
