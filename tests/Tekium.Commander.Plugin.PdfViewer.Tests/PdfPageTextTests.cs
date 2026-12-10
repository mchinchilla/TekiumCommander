using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.PdfViewer.Tests;

/// <summary>A page's text and where each character is drawn, from PDFium (docs/adr/0061).</summary>
public sealed class PdfPageTextTests
{
    private readonly PdfFileViewer _viewer = new();

    [Fact]
    public async Task TheTextComesWithABoxPerCharacterWhereThePageDrawsIt()
    {
        await using IPageDocument document = await OpenAsync(PdfBytes.Text((300, 200, 0, [(20, 150, "find the needle"), (20, 100, "second line")])));
        IPageText text = Assert.IsAssignableFrom<IPageText>(document);

        PageText page = Assert.IsType<PageText>((await text.ReadTextAsync(0, CancellationToken.None)).Value);

        Assert.Contains("find the needle", page.Text, StringComparison.Ordinal);
        Assert.Contains("second line", page.Text, StringComparison.Ordinal);
        Assert.Equal(page.Text.Length, page.Boxes.Length);

        // "n" of "needle": the baseline at 150 from the bottom is 50 from the top; 12 pt letters sit just above it.
        int at = page.Text.IndexOf("needle", StringComparison.Ordinal);
        PageTextBox n = page.Boxes.Span[at];
        Assert.False(n.IsEmpty);
        Assert.InRange(n.Left, 60, 120);
        Assert.InRange(n.Bottom, 45, 53);
        Assert.InRange(n.Top, 38, 50);

        // The second line is lower on the page.
        PageTextBox s = page.Boxes.Span[page.Text.IndexOf("second", StringComparison.Ordinal)];
        Assert.InRange(s.Top, n.Top + 40, n.Top + 60);
    }

    [Fact]
    public async Task OnARotatedPageTheBoxesAreWhereTheUprightPageDrawsThem()
    {
        // /Rotate 90 turns the page a quarter clockwise: 300 × 200 is drawn 200 × 300, and text at the bottom left
        // runs down its left side.
        await using IPageDocument document = await OpenAsync(PdfBytes.Text((300, 200, 90, [(20, 20, "turned")])));
        PageText page = Assert.IsType<PageText>((await ((IPageText)document).ReadTextAsync(0, CancellationToken.None)).Value);

        PageTextBox t = page.Boxes.Span[page.Text.IndexOf('t', StringComparison.Ordinal)];
        PageTextBox d = page.Boxes.Span[page.Text.IndexOf('d', StringComparison.Ordinal)];
        Assert.InRange(t.Right, 0, 200);
        Assert.InRange(t.Bottom, 0, 300);
        Assert.True(d.Top > t.Top, $"t {t}, d {d}");   // reading on goes down the upright page
    }

    [Fact]
    public async Task APageWithoutTextHasNone()
    {
        await using IPageDocument document = await OpenAsync(PdfBytes.Pages((100, 100, 0)));

        PageText page = Assert.IsType<PageText>((await ((IPageText)document).ReadTextAsync(0, CancellationToken.None)).Value);

        Assert.Equal(string.Empty, page.Text);
    }

    [Fact]
    public async Task ACancelledReadSaysSo()
    {
        await using IPageDocument document = await OpenAsync(PdfBytes.Pages((100, 100, 0)));
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        Assert.IsType<Abstractions.Listing.Cancelled>((await ((IPageText)document).ReadTextAsync(0, stop.Token)).Value);
    }

    private async Task<IPageDocument> OpenAsync(byte[] pdf)
    {
        var provider = new BytesProvider(randomAccess: true);
        VfsPath path = provider.Add("/doc.pdf", pdf);
        ViewerProbe probe = new("file", pdf.Length, pdf.AsMemory(0, Math.Min(pdf.Length, ViewerProbe.HeadLength)));
        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, probe), CancellationToken.None);
        return Assert.IsType<PageView>(result.Value).Document;
    }
}
