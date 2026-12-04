using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Viewing;
using Xunit;

namespace Tekium.Commander.Plugin.ImageViewer.Tests;

/// <summary>Recognizing images by their first bytes and reading their size from the headers (docs/adr/0036 §2–3).</summary>
public sealed class ImageFileViewerTests
{
    private readonly ImageFileViewer _viewer = new();

    public static TheoryData<string, byte[], int, int> Sizes => new()
    {
        { "png", ImageBytes.Png(640, 480), 640, 480 },
        { "gif", ImageBytes.Gif(320, 200), 320, 200 },
        { "bmp", ImageBytes.Bmp(800, 600), 800, 600 },
        { "bmp top-down", ImageBytes.Bmp(800, -600), 800, 600 },
        { "bmp os/2", ImageBytes.Bmp(64, 32, dibSize: 12), 64, 32 },
        { "webp lossy", ImageBytes.WebP("VP8 ", 1024, 768), 1024, 768 },
        { "webp lossless", ImageBytes.WebP("VP8L", 300, 150), 300, 150 },
        { "webp extended", ImageBytes.WebP("VP8X", 5000, 4000), 5000, 4000 },
        { "ico, the largest entry", ImageBytes.Ico((16, 16), (0, 0), (48, 48)), 256, 256 },
        { "ico holding a png larger than 256", ImageBytes.IcoWithPng(512, 512), 512, 512 },
        { "jpeg", ImageBytes.Jpeg(4032, 3024), 4032, 3024 },
    };

    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task TheSizeComesFromTheHeaders(string format, byte[] data, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(data);
        Assert.Equal(new Matched(ImageFileViewer.Signature), Match("whatever.dat", data));

        await using IImageDocument document = await OpenAsync(data, randomAccess: true);

        Assert.Equal((width, height), (document.Width, document.Height));
        Assert.Equal(ImageOrientation.Normal, document.Orientation);
        Assert.NotNull(format);
    }

    [Theory]
    [InlineData("notes.txt", new byte[] { (byte)'h', (byte)'i', (byte)'\n' })]
    [InlineData("photo.jpg", new byte[] { 0x50, 0x4B, 3, 4 })]   // a zip named like a photo
    [InlineData("a.bmp", new byte[] { (byte)'B', (byte)'M', 1, 2, 3 })]
    [InlineData("empty.png", new byte[0])]
    public void TheNameDoesNotMakeAnImage(string name, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Assert.Equal(new NoMatch(), Match(name, data));
    }

    [Theory]
    [InlineData(6, true, ImageOrientation.Rotate90)]
    [InlineData(6, false, ImageOrientation.Rotate90)]
    [InlineData(8, true, ImageOrientation.Rotate270)]
    [InlineData(3, false, ImageOrientation.Rotate180)]
    [InlineData(9, true, ImageOrientation.Normal)]   // out of range: as stored
    public async Task AJpegSaysHowToTurnIt(ushort tag, bool littleEndian, ImageOrientation expected)
    {
        byte[] data = ImageBytes.Jpeg(4000, 3000, ImageBytes.Exif(tag, littleEndian));

        await using IImageDocument document = await OpenAsync(data, randomAccess: true);

        Assert.Equal(expected, document.Orientation);
        Assert.Equal((4000, 3000), (document.Width, document.Height));
    }

    [Fact]
    public async Task AThumbnailsFrameHeaderIsNotTheImages()
    {
        // The EXIF segment carries a whole small JPEG; walking by lengths skips it.
        byte[] thumbnail = ImageBytes.Jpeg(160, 120);
        byte[] data = ImageBytes.Jpeg(6000, 4000, ImageBytes.Exif(1, littleEndian: true, trailing: thumbnail));

        await using IImageDocument document = await OpenAsync(data, randomAccess: true);

        Assert.Equal((6000, 4000), (document.Width, document.Height));
    }

    [Fact]
    public async Task OnAHandleReadOnlyInOrderTheContentStillStartsAtTheFirstByte()
    {
        // Metadata well past the probe's 8 KiB before the frame header: the plugin reads it, then gives it back.
        byte[] padding = new byte[60_000];
        byte[] data = ImageBytes.Jpeg(1920, 1080, ImageBytes.Segment(0xE2, padding), ImageBytes.Exif(6, false), ImageBytes.Segment(0xED, padding));

        await using IImageDocument document = await OpenAsync(data, randomAccess: false);

        Assert.Equal((1920, 1080, ImageOrientation.Rotate90), (document.Width, document.Height, document.Orientation));
        Assert.Equal(data, await ReadAllAsync(document));
    }

    [Fact]
    public async Task ARandomAccessHandleGivesTheWholeContentToo()
    {
        byte[] data = [.. ImageBytes.Png(10, 10), .. new byte[20_000]];
        data[^1] = 0x7F;

        await using IImageDocument document = await OpenAsync(data, randomAccess: true);

        Assert.Equal(data, await ReadAllAsync(document));
        Assert.Equal(data.Length, document.Length);
    }

    public static TheoryData<string, byte[]> Damaged => new()
    {
        { "png of width 0", ImageBytes.Png(0, 10) },
        { "png cut in its header", ImageBytes.Png(10, 10)[..20] },
        { "png without IHDR first", Corrupt(ImageBytes.Png(10, 10), 12) },
        { "bmp of the smallest height", ImageBytes.Bmp(10, int.MinValue) },
        { "jpeg with data before its frame header", [0xFF, 0xD8, .. ImageBytes.Segment(0xDA, [1, 1, 0, 0, 63, 0]), 0xFF, 0xD9] },
        { "jpeg ending in its metadata", ImageBytes.Jpeg(10, 10, ImageBytes.Exif(1, true))[..12] },
        { "jpeg without markers", [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, .. new byte[14], 0x00, 0x11] },
        { "webp of an unknown chunk", ImageBytes.WebP("ALPH", 1, 1) },
    };

    [Theory]
    [MemberData(nameof(Damaged))]
    public async Task HeadersThatDoNotHoldTogetherAreDamaged(string what, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var provider = new BytesProvider(randomAccess: true);
        VfsPath path = provider.Add("/image", data);

        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(data)), CancellationToken.None);

        Unreadable unreadable = Assert.IsType<Unreadable>(result.Value);
        Assert.Equal(UnreadableReason.Damaged, unreadable.Reason);
        Assert.Equal(0, provider.OpenHandles);
        Assert.NotNull(what);
    }

    [Fact]
    public async Task HeadersPastTheLimitAreDamaged()
    {
        // Twenty 64 KiB segments before any frame header: more than any real file carries.
        byte[][] segments = new byte[20][];
        Array.Fill(segments, ImageBytes.Segment(0xE2, new byte[65_000]));
        byte[] data = ImageBytes.Jpeg(10, 10, segments);
        var provider = new BytesProvider(randomAccess: false);
        VfsPath path = provider.Add("/image", data);

        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(data)), CancellationToken.None);

        Assert.Equal(UnreadableReason.Damaged, Assert.IsType<Unreadable>(result.Value).Reason);
        Assert.Equal(0, provider.OpenHandles);
    }

    [Fact]
    public async Task DisposingTheDocumentClosesTheFile()
    {
        var provider = new BytesProvider(randomAccess: false);
        byte[] data = ImageBytes.Gif(1, 1);
        VfsPath path = provider.Add("/a.gif", data);
        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(data)), CancellationToken.None);
        IImageDocument document = Assert.IsType<ImageView>(result.Value).Document;
        Assert.Equal(ImageEncoding.Gif, document.Encoding);
        Assert.Equal(1, provider.OpenHandles);

        await document.DisposeAsync();

        Assert.Equal(0, provider.OpenHandles);
    }

    private static byte[] Corrupt(byte[] data, int at)
    {
        data[at] ^= 0xFF;
        return data;
    }

    private static ViewerProbe Probe(byte[] data) => new("image", data.Length, data.AsMemory(0, Math.Min(data.Length, ViewerProbe.HeadLength)));

    private object? Match(string name, byte[] data) =>
        _viewer.Match(new ViewerProbe(name, data.Length, data.AsMemory(0, Math.Min(data.Length, ViewerProbe.HeadLength)))).Value;

    private async Task<IImageDocument> OpenAsync(byte[] data, bool randomAccess)
    {
        var provider = new BytesProvider(randomAccess);
        VfsPath path = provider.Add("/image", data);
        OpenViewResult result = await _viewer.OpenAsync(new ViewerSource(provider, path, Probe(data)), CancellationToken.None);
        return Assert.IsType<ImageView>(result.Value).Document;
    }

    private static async Task<byte[]> ReadAllAsync(IImageDocument document)
    {
        var all = new MemoryStream();
        byte[] buffer = new byte[3000];
        while (true)
        {
            ReadResult read = await document.ReadAsync(buffer, CancellationToken.None);
            int count = Assert.IsType<BytesRead>(read.Value).Count;
            if (count == 0)
            {
                return all.ToArray();
            }

            await all.WriteAsync(buffer.AsMemory(0, count));
        }
    }
}
