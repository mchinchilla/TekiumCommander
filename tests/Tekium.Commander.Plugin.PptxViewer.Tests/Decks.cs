using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugin.PptxViewer.Tests;

/// <summary>Reading presentations written by <see cref="PptxBytes"/>, and looking into what comes out.</summary>
internal static class Decks
{
    public const string Types = PptxBytes.Types;

    public static readonly VfsPath Path = new("bytes", "/deck.pptx");

    public static Presentation Read(byte[] data) =>
        Assert.IsType<SlideView>(PptxFileViewer.Parse(Path, data, data.Length, CancellationToken.None).Value).Presentation;

    /// <summary>The first slide's elements.</summary>
    public static IReadOnlyList<SlideElement> Elements(byte[] data) => Read(data).Slides[0].Elements;

    /// <summary>The only element of the first slide.</summary>
    public static SlideElement Single(byte[] data) => Assert.Single(Elements(data));

    public static SlideText Text(SlideElement element) => Assert.IsType<SlideText>(element.Content?.Value);

    /// <summary>A text's paragraphs, each its runs' text joined, one per line.</summary>
    public static string Plain(SlideText text) =>
        string.Join("\n", text.Paragraphs.Select(paragraph => string.Concat(paragraph.Runs.Select(run => run.Text))));

    public static uint Solid(SlideFill? fill) => Assert.IsType<SolidFill>(fill?.Value).Color;

    /// <summary>A graphic frame of this kind (<c>table</c>, <c>chart</c>) holding <paramref name="data"/>, its bounds in EMU.</summary>
    public static string Frame(string uri, string data, long x = 0, long y = 0, long width = 1828800, long height = 1000000) =>
        "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"40\" name=\"Frame\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>" +
        $"<p:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{width}\" cy=\"{height}\"/></p:xfrm>" +
        $"<a:graphic><a:graphicData uri=\"{uri}\">{data}</a:graphicData></a:graphic></p:graphicFrame>";

    /// <summary>A PNG's signature and header: enough for its kind and size to be known.</summary>
    public static byte[] PngHeader(int width, int height) =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8,
        (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
        (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
        8, 6, 0, 0, 0,
    ];
}
