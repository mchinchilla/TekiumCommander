using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>F3 on an image, with the real image viewer loaded as a plugin and Skia decoding (docs/adr/0036).</summary>
[Collection("Clipboard")]   // one for the whole process: these classes take turns
public sealed class ImageViewerWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-image-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public ImageViewerWindowTests()
    {
        // Wider than high, blue on the left half and red on the right: where each half lands says how it was drawn.
        File.WriteAllBytes(Path.Combine(_folder, "halves.png"), Halves(SKEncodedImageFormat.Png));
        File.WriteAllBytes(Path.Combine(_folder, "turned.jpg"), WithOrientation(Halves(SKEncodedImageFormat.Jpeg), 6));
        File.WriteAllBytes(Path.Combine(_folder, "halves.webp"), Halves(SKEncodedImageFormat.Webp));
        // The signature and a whole header, and no pixel data after them.
        File.WriteAllBytes(Path.Combine(_folder, "damaged.png"), Halves(SKEncodedImageFormat.Png)[..33]);
        File.WriteAllBytes(Path.Combine(_folder, "huge.png"), HugePngHeader());
        using ZipArchive zip = ZipFile.Open(Path.Combine(_folder, "a.zip"), ZipArchiveMode.Create);
        using Stream inside = zip.CreateEntry("inside.png", CompressionLevel.Optimal).Open();
        inside.Write(Halves(SKEncodedImageFormat.Png));
    }

    [Fact]
    public Task F3OpensAnImageFittedAndEscClosesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        Select(harness.ViewModel.Left, "halves.png");

        Press(harness.Window, PhysicalKey.F3);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<ImageViewerWindow>().Any());

        ImageViewerWindow window = harness.Window.OwnedWindows.OfType<ImageViewerWindow>().Single();
        ImageViewerViewModel viewer = Assert.IsType<ImageViewerViewModel>(window.DataContext);
        await viewer.Loaded;
        Assert.Null(viewer.Problem);
        Assert.Equal(new PixelSize(400, 200), viewer.Image!.PixelSize);
        Assert.Equal("PNG", viewer.EncodingName);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageDimensions(400, 200), viewer.DimensionsText);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(harness.ViewModel.Strings.ViewerImageZoom(1.0), viewer.ZoomText);   // smaller than the window: never enlarged
        Snapshots.Save(window, "viewer-image");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;

        Assert.Null(viewer.Image);
        Assert.Empty(harness.ViewModel.Viewers!.Open);
    });

    [Fact]
    public Task AJpegIsShownUpright() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ImageViewerWindow window, ImageViewerViewModel viewer) = await ShowAsync(harness, "turned.jpg");

        Assert.Equal(ImageOrientation.Rotate90, viewer.Orientation);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageDimensions(200, 400), viewer.DimensionsText);

        // A quarter turn clockwise: the left half (blue) goes on top.
        Assert.Equal(Colors.Blue, Sample(window, 0, -0.25), ColourComparer.Instance);
        Assert.Equal(Colors.Red, Sample(window, 0, 0.25), ColourComparer.Instance);
        window.Close();
    });

    [Fact]
    public Task AnImageIsNeverMirroredInARightToLeftWindow() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ImageViewerWindow window, _) = await ShowAsync(harness, "halves.webp", FlowDirection.RightToLeft);

        Assert.Equal(Colors.Blue, Sample(window, -0.25, 0), ColourComparer.Instance);
        Assert.Equal(Colors.Red, Sample(window, 0.25, 0), ColourComparer.Instance);
        window.Close();
    });

    [Fact]
    public Task TheKeysZoomAndFit() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ImageViewerWindow window, ImageViewerViewModel viewer) = await ShowAsync(harness, "halves.png");
        ImageSurface surface = window.FindControl<ImageSurface>("Surface")!;

        Press(window, PhysicalKey.Equal);
        Assert.Equal(1.5, surface.Zoom, 3);
        Press(window, PhysicalKey.Minus);
        Press(window, PhysicalKey.Minus);
        Assert.Equal(2.0 / 3, surface.Zoom, 3);
        Press(window, PhysicalKey.Digit1);
        Assert.Equal(1, surface.Zoom, 3);
        Press(window, PhysicalKey.Digit0);
        Assert.True(surface.IsFitted);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageZoom(1.0), viewer.ZoomText);
        window.Close();
    });

    [Fact]
    public Task CopyingPutsTheWholeImageUprightAndItOutlivesTheViewer() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ImageViewerWindow window, ImageViewerViewModel viewer) = await ShowAsync(harness, "turned.jpg");
        window.FindControl<ImageSurface>("Surface")!.ZoomIn();   // the zoom does not change what is copied

        await window.CopyAsync();
        window.Close();
        await viewer.Closed;   // its own pixels are gone

        using Bitmap copied = (await harness.Window.Clipboard!.TryGetBitmapAsync())!;
        Assert.Equal(new PixelSize(200, 400), copied.PixelSize);
        using var encoded = new MemoryStream();
        copied.Save(encoded, new PngBitmapEncoderOptions());
        using SKBitmap pixels = SKBitmap.Decode(encoded.ToArray());
        Assert.True(pixels.GetPixel(100, 50) is { Blue: > 200, Red: < 50 });     // the stored left half is on top
        Assert.True(pixels.GetPixel(100, 350) is { Red: > 200, Blue: < 50 });
    });

    [Fact]
    public Task DamagedPixelDataIsReportedInTheWindow() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ImageViewerWindow window, ImageViewerViewModel viewer) = await ShowAsync(harness, "damaged.png");

        Assert.Null(viewer.Image);
        Assert.Equal(harness.ViewModel.Strings.ErrorUnreadableDamaged, viewer.Problem);
        window.Close();
    });

    [Fact]
    public Task AnImageTooLargeIsNotRead() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "huge.png")));
        ImageViewerViewModel viewer = Assert.IsType<ImageViewerReady>(opening.Value).Viewer;
        await viewer.Loaded;

        Assert.Null(viewer.Image);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageTooLarge(viewer.DimensionsText), viewer.Problem);
        Assert.False(viewer.DependsOn("tekium.viewer.image"));
        await viewer.CloseAsync();
    });

    [Fact]
    public Task AnImageInsideAZipStaysOpenWhenTheArchivesPluginUnloads() => UiThread.Run(async () =>
    {
        // Once decoded, the image is the app's: neither plugin holds anything of the window (docs/adr/0036 §5).
        using WindowHarness harness = await OpenAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        harness.Catalog.TryGetArchiveScheme("a.zip", out string? scheme);
        VfsPath inside = new VfsPath(scheme!, "/inside.png") with { Container = new VfsContainer(VfsPath.Local(Path.Combine(_folder, "a.zip"))) };
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(inside);
        ImageViewerViewModel viewer = Assert.IsType<ImageViewerReady>(opening.Value).Viewer;

        // Not asked before it loads: a small image may be decoded already (on Linux it was). That the viewer depends on
        // the plugins while it reads is ClosingWhileTheFileIsBeingReadGivesTheDocumentBack's, with a read held open.
        await viewer.Loaded;
        Assert.False(viewer.DependsOn("tekium.archives"));

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.Contains(viewer, harness.ViewModel.Viewers.Open);
        Assert.Equal(new PixelSize(400, 200), viewer.Image!.PixelSize);
        opening = default;
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the archives plugin's context is still referenced by a decoded image");
        await viewer.CloseAsync();
    });

    [Fact]
    public Task ClosingWhileLoadingLeavesNoImage() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "halves.png")));
        ImageViewerViewModel viewer = Assert.IsType<ImageViewerReady>(opening.Value).Viewer;

        await viewer.CloseAsync();

        Assert.Null(viewer.Image);
        Assert.False(viewer.DependsOn("tekium.viewer.image"));
        Assert.Empty(harness.ViewModel.Viewers.Open);
    });

    [Fact]
    public Task ClosingWhileTheFileIsBeingReadGivesTheDocumentBack() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var document = new HeldDocument();
        bool removed = false;
        var viewer = new ImageViewerViewModel(document, "slow.png", "slow.png", ["tekium.viewer.image"], harness.ViewModel.Format, _ => removed = true);
        viewer.Start();
        await document.Reading.Task;
        Assert.True(viewer.DependsOn("tekium.viewer.image"));

        Task closing = viewer.CloseAsync();
        Assert.False(viewer.Closed.IsCompleted);
        document.Release.SetResult();   // the read in flight still brings bytes back
        await closing;

        Assert.True(viewer.Closed.IsCompleted);
        Assert.True(document.Disposed);
        Assert.True(removed);
        Assert.Null(viewer.Image);
        Assert.False(viewer.DependsOn("tekium.viewer.image"));
    });

    [Theory]
    [InlineData(ImageOrientation.Normal, 1, 0)]
    [InlineData(ImageOrientation.FlipHorizontal, -1, 0)]
    [InlineData(ImageOrientation.Rotate180, -1, 0)]
    [InlineData(ImageOrientation.FlipVertical, 1, 0)]
    [InlineData(ImageOrientation.Transpose, 0, 1)]
    [InlineData(ImageOrientation.Rotate90, 0, 1)]
    [InlineData(ImageOrientation.Transverse, 0, -1)]
    [InlineData(ImageOrientation.Rotate270, 0, -1)]
    public void TheStoredRightEdgeGoesWhereExifSays(ImageOrientation orientation, double x, double y)
    {
        // The middle of the stored right edge: right, left, below or above once upright.
        Point moved = new Point(1, 0).Transform(ImageSurface.Upright(orientation));
        Assert.Equal(new Point(x, y), moved);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(ImageViewerWindow Window, ImageViewerViewModel Viewer)> ShowAsync(WindowHarness harness, string name, FlowDirection direction = FlowDirection.LeftToRight)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, name)));
        ImageViewerViewModel viewer = Assert.IsType<ImageViewerReady>(opening.Value).Viewer;
        var window = new ImageViewerWindow(viewer) { FlowDirection = direction };
        window.Show(harness.Window);
        await viewer.Loaded;
        Dispatcher.UIThread.RunJobs();
        return (window, viewer);
    }

    /// <summary>The colour at a point of the image surface, in fractions of its size from its centre.</summary>
    private static Color Sample(ImageViewerWindow window, double across, double down)
    {
        ImageSurface surface = window.FindControl<ImageSurface>("Surface")!;
        Point centre = surface.TranslatePoint(new Point(surface.Bounds.Width / 2, surface.Bounds.Height / 2), window)!.Value;
        double side = Math.Min(surface.Bounds.Width, surface.Bounds.Height) / 2;   // inside the image, whichever way it lies
        Point at = new(centre.X + (across * side), centre.Y + (down * side));
        using WriteableBitmap frame = window.CaptureRenderedFrame()!;
        using var pixels = frame.Lock();
        int x = (int)(at.X * frame.PixelSize.Width / window.Bounds.Width);
        int y = (int)(at.Y * frame.PixelSize.Height / window.Bounds.Height);
        byte[] pixel = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(pixels.Address + (y * pixels.RowBytes) + (x * 4), pixel, 0, 4);
        return pixels.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? Color.FromRgb(pixel[0], pixel[1], pixel[2])
            : Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static byte[] Halves(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(400, 200);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var blue = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(0, 0, 200, 200, blue);
        }

        using SKImage image = SKImage.FromBitmap(bitmap);
        return image.Encode(format, 95).ToArray();
    }

    /// <summary>The JPEG with an EXIF segment carrying one Orientation tag, right after its start marker.</summary>
    private static byte[] WithOrientation(byte[] jpeg, ushort orientation)
    {
        byte[] tiff = [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, (byte)(orientation >> 8), (byte)orientation, 0, 0, 0, 0, 0, 0];
        byte[] payload = [.. "Exif\0\0"u8, .. tiff];
        byte[] segment = [0xFF, 0xE1, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload];
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }

    /// <summary>A PNG whose header says 20 000 × 20 000: 400 million pixels, past the limit. Nothing after it.</summary>
    private static byte[] HugePngHeader()
    {
        byte[] data = new byte[33];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(data, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(16), 20_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(20), 20_000);
        return data;
    }

    private static void Select(PanelViewModel panel, string name)
    {
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            if (panel.Rows[i].Name == name)
            {
                panel.SelectedIndex = i;
                Dispatcher.UIThread.RunJobs();
                return;
            }
        }

        Assert.Fail($"no row '{name}'");
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A PNG whose first read waits until released, then returns bytes whatever the token says.</summary>
    private sealed class HeldDocument : IImageDocument
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Disposed { get; private set; }

        public ImageEncoding Encoding => ImageEncoding.Png;

        public int Width => 400;

        public int Height => 200;

        public ImageOrientation Orientation => ImageOrientation.Normal;

        public long Length => 1000;

        public async ValueTask<Tekium.Commander.Abstractions.Files.ReadResult> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            Reading.TrySetResult();
            await Release.Task;
            return new Tekium.Commander.Abstractions.Files.BytesRead(Math.Min(buffer.Length, 100));
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Colours within a JPEG's error of each other.</summary>
    private sealed class ColourComparer : IEqualityComparer<Color>
    {
        public static readonly ColourComparer Instance = new();

        public bool Equals(Color x, Color y) => Math.Abs(x.R - y.R) < 40 && Math.Abs(x.G - y.G) < 40 && Math.Abs(x.B - y.B) < 40;

        public int GetHashCode(Color obj) => 0;
    }
}
