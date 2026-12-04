using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>F3 on a PDF, with the real PDF viewer loaded as a plugin and PDFium drawing (docs/adr/0037).</summary>
public sealed class PageViewerWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-pdf-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public PageViewerWindowTests()
    {
        // Letter pages, then one turned a quarter by /Rotate: blue on each page's left half, red on its right.
        File.WriteAllBytes(Path.Combine(_folder, "book.pdf"), PdfBytes.Pages((612, 792, 0), (612, 792, 0), (612, 792, 0), (792, 612, 90)));
        using ZipArchive zip = ZipFile.Open(Path.Combine(_folder, "a.zip"), ZipArchiveMode.Create);
        using Stream inside = zip.CreateEntry("inside.pdf", CompressionLevel.Optimal).Open();
        inside.Write(PdfBytes.Pages((300, 300, 0)));
    }

    [Fact]
    public Task F3OpensAPdfFittedToTheWidthAndEscClosesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        Select(harness.ViewModel.Left, "book.pdf");

        Press(harness.Window, PhysicalKey.F3);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<PageViewerWindow>().Any());

        PageViewerWindow window = harness.Window.OwnedWindows.OfType<PageViewerWindow>().Single();
        PageViewerViewModel viewer = Assert.IsType<PageViewerViewModel>(window.DataContext);
        Assert.Equal("PDF", viewer.FormatName);
        Assert.Equal(4, viewer.Pages.Count);
        Assert.Equal(harness.ViewModel.Strings.ViewerPagesPosition(1, 4), viewer.PositionText);
        await DrawnAsync(window, viewer);
        Assert.Equal(Colors.Blue, Sample(window, 0.25, 0.3));
        Assert.Equal(Colors.Red, Sample(window, 0.75, 0.3));
        Snapshots.Save(window, "viewer-pdf");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;

        Assert.Empty(harness.ViewModel.Viewers!.Open);
    });

    [Fact]
    public Task PageDownGoesToTheNextPageAndARotatedPageIsUpright() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (PageViewerWindow window, PageViewerViewModel viewer) = await ShowAsync(harness, "book.pdf");
        PagesView pages = window.FindControl<PagesView>("Pages")!;

        Press(window, PhysicalKey.PageDown);
        Assert.Equal(1, pages.CurrentPage);
        Assert.Equal(harness.ViewModel.Strings.ViewerPagesPosition(2, 4), viewer.PositionText);
        Press(window, PhysicalKey.End);
        Assert.Equal(3, pages.CurrentPage);

        // The last page, landscape turned a quarter clockwise: portrait, its left half (blue) on top.
        Press(window, PhysicalKey.Digit0);
        pages.GoToPage(3);
        await DrawnAsync(window, viewer);
        Assert.Equal(Colors.Blue, Sample(window, 0.5, PageFraction(pages, 3, 0.25)));
        Assert.Equal(Colors.Red, Sample(window, 0.5, PageFraction(pages, 3, 0.75)));
        window.Close();
    });

    [Fact]
    public Task TheKeysZoom() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (PageViewerWindow window, PageViewerViewModel viewer) = await ShowAsync(harness, "book.pdf");
        PagesView pages = window.FindControl<PagesView>("Pages")!;
        Assert.True(pages.IsFittedToWidth);

        Press(window, PhysicalKey.Digit1);
        Assert.Equal(1, pages.Zoom, 3);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageZoom(1.0), viewer.ZoomText);
        Press(window, PhysicalKey.Equal);
        Assert.Equal(1.25, pages.Zoom, 3);
        Press(window, PhysicalKey.Digit0);
        Assert.True(pages.IsFittedToWidth);
        window.Close();
    });

    [Fact]
    public Task UnloadingTheArchivesPluginClosesAPdfInsideAZip() => UiThread.Run(async () =>
    {
        // Unlike an image, the document stays the plugin's while the window is open: unloading closes it.
        using WindowHarness harness = await OpenAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        harness.Catalog.TryGetArchiveScheme("a.zip", out string? scheme);
        VfsPath inside = new VfsPath(scheme!, "/inside.pdf") with { Container = new VfsContainer(VfsPath.Local(Path.Combine(_folder, "a.zip"))) };
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(inside);
        PageViewerViewModel viewer = Assert.IsType<PageViewerReady>(opening.Value).Viewer;
        var window = new PageViewerWindow(viewer);
        window.Show(harness.Window);
        await DrawnAsync(window, viewer);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(viewer.Closed.IsCompleted);
        Assert.False(window.IsVisible);
        window = null!;
        viewer = null!;
        opening = default;
        Collect(context);
        Assert.False(context.IsAlive, "the archives plugin's context is still referenced after its PDF viewer closed");
    });

    [Fact]
    public Task UnloadingThePdfPluginClosesItsViewersAndItIsCollected() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (PageViewerWindow window, PageViewerViewModel viewer) = await ShowAsync(harness, "book.pdf");

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.viewer.pdf", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(viewer.Closed.IsCompleted);
        Assert.False(window.IsVisible);
        Assert.Empty(harness.ViewModel.Viewers!.Open);
        window = null!;
        viewer = null!;
        Collect(context);
        Assert.False(context.IsAlive, "the PDF viewer's context is still referenced after its viewers closed");
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(PageViewerWindow Window, PageViewerViewModel Viewer)> ShowAsync(WindowHarness harness, string name)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, name)));
        PageViewerViewModel viewer = Assert.IsType<PageViewerReady>(opening.Value).Viewer;
        var window = new PageViewerWindow(viewer);
        window.Show(harness.Window);
        await DrawnAsync(window, viewer);
        return (window, viewer);
    }

    /// <summary>Renders until no page drawing is pending: the frame asks, the pool draws, the next frame shows.</summary>
    private static async Task DrawnAsync(Window window, PageViewerViewModel viewer)
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame())
            {
            }

            await viewer.Drawing;
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Collect(WeakReference context)
    {
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    /// <summary>Where a fraction of a page's height is, as a fraction of the view's height.</summary>
    private static double PageFraction(PagesView pages, int page, double fraction)
    {
        Rect bounds = pages.Bounds;
        double scale = pages.Zoom * 96 / 72;
        double tops = 12;
        PageViewerViewModel source = pages.Source!;
        for (int i = 0; i < page; i++)
        {
            tops += (source.Pages[i].Height * scale) + 12;
        }

        double y = tops + (source.Pages[page].Height * scale * fraction) - pages.Top;
        return y / bounds.Height;
    }

    /// <summary>The colour at a point of the pages view, in fractions of its size.</summary>
    private static Color Sample(PageViewerWindow window, double across, double down)
    {
        PagesView pages = window.FindControl<PagesView>("Pages")!;
        Point at = pages.TranslatePoint(new Point(pages.Bounds.Width * across, pages.Bounds.Height * down), window)!.Value;
        using var frame = window.CaptureRenderedFrame()!;
        using var pixels = frame.Lock();
        int x = (int)(at.X * frame.PixelSize.Width / window.Bounds.Width);
        int y = (int)(at.Y * frame.PixelSize.Height / window.Bounds.Height);
        byte[] pixel = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(pixels.Address + (y * pixels.RowBytes) + (x * 4), pixel, 0, 4);
        return pixels.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? Color.FromRgb(pixel[0], pixel[1], pixel[2])
            : Color.FromRgb(pixel[2], pixel[1], pixel[0]);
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
}
