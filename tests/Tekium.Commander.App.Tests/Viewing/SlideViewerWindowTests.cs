using System.IO.Compression;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using SkiaSharp;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>F3 on a presentation, with the real presentation viewer loaded as a plugin (docs/adr/0040).</summary>
public sealed class SlideViewerWindowTests : IDisposable
{
    private static readonly Color Red = Color.FromRgb(0xFF, 0, 0);
    private static readonly Color Green = Color.FromRgb(0, 0x80, 0);

    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-pptx-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public SlideViewerWindowTests()
    {
        File.WriteAllBytes(Path.Combine(_folder, "deck.pptx"), Deck());
        File.WriteAllBytes(Path.Combine(_folder, "long.pptx"), PptxBytes.Presentation(
            [.. Enumerable.Range(1, 30).Select(n => new PptxSlide(PptxBytes.Placeholder(2, "title", null, $"Slide {n}")))]));
        using ZipArchive zip = ZipFile.Open(Path.Combine(_folder, "a.zip"), ZipArchiveMode.Create);
        using Stream inside = zip.CreateEntry("inside.pptx", CompressionLevel.Optimal).Open();
        inside.Write(Deck());
    }

    [Fact]
    public Task F3OpensAPresentationAndEscClosesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        Select(harness.ViewModel.Left, "deck.pptx");

        Press(harness.Window, PhysicalKey.F3);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<SlideViewerWindow>().Any());

        SlideViewerWindow window = harness.Window.OwnedWindows.OfType<SlideViewerWindow>().Single();
        SlideViewerViewModel viewer = Assert.IsType<SlideViewerViewModel>(window.DataContext);
        Render(window);
        Assert.Equal("PPTX", viewer.FormatName);
        Assert.Equal(harness.ViewModel.Strings.ViewerSlidesPosition(1, 3), viewer.PositionText);
        Assert.Null(viewer.Notice);

        // The ring is drawn and its hole is not: a path is filled even-odd.
        SlidesView slides = window.GetVisualDescendants().OfType<SlidesView>().Single();
        Assert.Equal(Red, Sample(window, slides, 0, new Point(125, 200)));
        Assert.Equal(Colors.White, Sample(window, slides, 0, new Point(200, 200)));
        Snapshots.Save(window, "viewer-pptx");
        viewer.SelectAll();   // docs/adr/0068: every slide's text, without the notes
        Assert.Equal(
            string.Join(Environment.NewLine, "Quarterly plan", "In the theme's style", "Hidden", "Item\tValue", "North\t12"),
            await viewer.CopyAsync());

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;
        Assert.Empty(harness.ViewModel.Viewers!.Open);
    });

    [Fact]
    public Task PageDownGoesSlideBySlideAndTheFooterSaysWhichWithItsNotes() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SlideViewerWindow window, SlideViewerViewModel viewer) = await ShowAsync(harness, "deck.pptx");
        Tekium.Commander.App.Localization.Strings strings = harness.ViewModel.Strings;
        Assert.Equal((string.Empty, string.Empty), (viewer.HiddenText, viewer.NotesText));

        Press(window, PhysicalKey.PageDown);
        Render(window);
        Assert.Equal(1, viewer.Current);
        Assert.Equal(strings.ViewerSlidesPosition(2, 3), viewer.PositionText);
        Assert.Equal(strings.ViewerSlidesHidden, viewer.HiddenText);
        Assert.Equal("Remember the budget", viewer.NotesText);
        Snapshots.Save(window, "viewer-pptx-notes");

        Press(window, PhysicalKey.PageDown);
        Assert.Equal((2, string.Empty), (viewer.Current, viewer.NotesText));
        Press(window, PhysicalKey.Home);
        Assert.Equal(0, viewer.Current);

        SlidesView slides = window.GetVisualDescendants().OfType<SlidesView>().Single();
        double fitted = slides.Zoom;
        Press(window, PhysicalKey.Equal);
        Assert.True(slides.Zoom > fitted);
        Assert.Equal(strings.ViewerImageZoom(slides.Zoom), viewer.ZoomText);
        Press(window, PhysicalKey.Digit1);
        Assert.Equal(1, slides.Zoom, 3);
        Press(window, PhysicalKey.Digit0);
        Assert.Equal(fitted, slides.Zoom, 3);
        window.Close();
    });

    [Fact]
    public Task APictureIsDrawnOnceDecodedAndCroppedAsTheFileSays() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SlideViewerWindow window, SlideViewerViewModel viewer) = await ShowAsync(harness, "deck.pptx");
        SlidesView slides = window.GetVisualDescendants().OfType<SlidesView>().Single();

        Press(window, PhysicalKey.End);
        await WindowHarness.Until(
            () => slides.Recorded > 0 && Sample(window, slides, 2, new Point(450, 350)) == Green,
            () => $"Recorded {slides.Recorded} slides; the picture's pixel is {Sample(window, slides, 2, new Point(450, 350))}; "
                + $"last failure: {viewer.Pictures.LastFailure ?? "none"}.");
        Render(window);
        Snapshots.Save(window, "viewer-pptx-picture");
        Assert.Equal(Green, Sample(window, slides, 2, new Point(450, 350)));
        await WindowHarness.Until(() => Sample(window, slides, 2, new Point(560, 350)) == Colors.Blue);
        Assert.Equal(Colors.Blue, Sample(window, slides, 2, new Point(640, 350)));   // stretched over the whole frame
        window.Close();
    });

    [Fact]
    public Task OnlyTheSlidesNearTheViewAreRecorded() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SlideViewerWindow window, SlideViewerViewModel viewer) = await ShowAsync(harness, "long.pptx");
        SlidesView slides = window.GetVisualDescendants().OfType<SlidesView>().Single();
        Assert.InRange(slides.Recorded, 1, 4);

        Press(window, PhysicalKey.End);
        Render(window);
        Assert.Equal(29, viewer.Current);
        Assert.InRange(slides.Recorded, 1, 4);
        window.Close();
    });

    [Fact]
    public Task InARightToLeftInterfaceTheSlidesAreNotMirrored() => UiThread.Run(async () =>
    {
        // The window mirrors around the slides; a slide is the file's own picture and keeps its sides.
        using WindowHarness harness = await OpenAsync();
        (SlideViewerWindow window, _) = await ShowAsync(harness, "deck.pptx", FlowDirection.RightToLeft);
        SlidesView slides = window.GetVisualDescendants().OfType<SlidesView>().Single();

        Point ring = OnWindow(window, slides, 0, new Point(125, 200));
        Point otherSide = OnWindow(window, slides, 0, new Point(275, 200));
        Assert.True(ring.X < otherSide.X, "a slide was mirrored");
        Assert.Equal(Red, Sample(window, slides, 0, new Point(125, 200)));
        window.Close();
    });

    [Fact]
    public async Task APresentationCutShortSaysSo()
    {
        RowFormat format = Formats.Invariant();
        var presentation = new Presentation("PPTX", 1, 720, 540, [new Slide(null, [])]) { Incomplete = true };
        await using var viewer = new SlideViewerViewModel(presentation, "deck.pptx", "/deck.pptx", format, _ => { });

        Assert.Equal(format.Strings.ViewerSlidesIncomplete, viewer.Notice);
    }

    [Fact]
    public Task UnloadingThePresentationPluginLeavesItsViewersOpenAndItIsCollected() => UiThread.Run(async () =>
    {
        // The presentation is plain data once opened: nothing of the plugin is left in the window.
        using WindowHarness harness = await OpenAsync();
        (SlideViewerWindow window, SlideViewerViewModel viewer) = await ShowAsync(harness, "deck.pptx");

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.viewer.pptx", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.False(viewer.Closed.IsCompleted);
        Assert.True(window.IsVisible);
        Collect(context);
        Assert.False(context.IsAlive, "the presentation viewer's context is still referenced by an open presentation");
        Press(window, PhysicalKey.PageDown);
        Render(window);
        Assert.Equal(1, viewer.Current);
        window.Close();
    });

    [Fact]
    public Task UnloadingTheArchivesPluginLeavesAPresentationFromAZipOpen() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        harness.Catalog.TryGetArchiveScheme("a.zip", out string? scheme);
        VfsPath inside = new VfsPath(scheme!, "/inside.pptx") with { Container = new VfsContainer(VfsPath.Local(Path.Combine(_folder, "a.zip"))) };
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(inside);
        SlideViewerViewModel viewer = Assert.IsType<SlideViewerReady>(opening.Value).Viewer;
        var window = new SlideViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(window.IsVisible);
        opening = default;
        Collect(context);
        Assert.False(context.IsAlive, "the archives plugin's context is still referenced by a presentation read from a zip");
        window.Close();
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>
    /// Three slides: a title, a shape in the theme's style and a red ring 200 points across at (100, 100); a hidden
    /// slide with notes; a table, a green picture at (400, 300), 100 by 100, and beside it at (550, 300) a red and blue
    /// picture cropped to its blue half.
    /// </summary>
    private static byte[] Deck()
    {
        const string Defaults =
            "<p:defaultTextStyle><a:lvl1pPr><a:defRPr sz=\"1800\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill></a:defRPr></a:lvl1pPr></p:defaultTextStyle>";
        const string Style =
            "<p:style><a:lnRef idx=\"2\"><a:schemeClr val=\"accent1\"><a:shade val=\"50000\"/></a:schemeClr></a:lnRef><a:fillRef idx=\"1\"><a:schemeClr val=\"accent1\"/></a:fillRef>" +
            "<a:effectRef idx=\"0\"><a:schemeClr val=\"accent1\"/></a:effectRef><a:fontRef idx=\"minor\"><a:schemeClr val=\"lt1\"/></a:fontRef></p:style>";
        const string Ring = "<a:prstGeom prst=\"donut\"><a:avLst/></a:prstGeom><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill>";
        string first =
            PptxBytes.Placeholder(2, "title", null, "Quarterly plan") +
            PptxBytes.Shape(3, Emu(100), Emu(100), Emu(200), Emu(200), Ring) +
            PptxBytes.Shape(4, Emu(400), Emu(300), Emu(200), Emu(80), "<a:prstGeom prst=\"roundRect\"><a:avLst/></a:prstGeom>", text: "In the theme's style", style: Style);
        string table =
            "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"5\" name=\"Table\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>" +
            $"<p:xfrm><a:off x=\"{Emu(50)}\" y=\"{Emu(150)}\"/><a:ext cx=\"{Emu(300)}\" cy=\"{Emu(60)}\"/></p:xfrm>" +
            "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblPr firstRow=\"1\" bandRow=\"1\"/>" +
            $"<a:tblGrid><a:gridCol w=\"{Emu(150)}\"/><a:gridCol w=\"{Emu(150)}\"/></a:tblGrid>" +
            $"<a:tr h=\"{Emu(30)}\">{Cell("Item")}{Cell("Value")}</a:tr><a:tr h=\"{Emu(30)}\">{Cell("North")}{Cell("12")}</a:tr>" +
            "</a:tbl></a:graphicData></a:graphic></p:graphicFrame>";
        string picture =
            "<p:pic><p:nvPicPr><p:cNvPr id=\"6\" name=\"Picture\"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed=\"rIdImage\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>" +
            $"<p:spPr><a:xfrm><a:off x=\"{Emu(400)}\" y=\"{Emu(300)}\"/><a:ext cx=\"{Emu(100)}\" cy=\"{Emu(100)}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>";
        string cropped =
            "<p:pic><p:nvPicPr><p:cNvPr id=\"7\" name=\"Cropped\"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed=\"rIdHalves\"/><a:srcRect l=\"50000\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>" +
            $"<p:spPr><a:xfrm><a:off x=\"{Emu(550)}\" y=\"{Emu(300)}\"/><a:ext cx=\"{Emu(100)}\" cy=\"{Emu(100)}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>";
        return PptxBytes.Presentation(
            [
                new PptxSlide(first),
                new PptxSlide(PptxBytes.Placeholder(2, "title", null, "Hidden")) { Attributes = "show=\"0\"", Notes = "Remember the budget" },
                new PptxSlide(table + picture + cropped)
                {
                    Relationships = [("rIdImage", PptxBytes.Types + "/image", "../media/image1.png"), ("rIdHalves", PptxBytes.Types + "/image", "../media/image2.png")],
                },
            ],
            parts: [("ppt/media/image1.png", GreenPng()), ("ppt/media/image2.png", Halves())],
            defaultTextStyle: Defaults);
    }

    private static string Cell(string text) =>
        $"<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"en-US\"/><a:t>{text}</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc>";

    private static long Emu(double points) => (long)(points * 12700);

    /// <summary>A PNG red on its left half and blue on its right.</summary>
    private static byte[] Halves()
    {
        using var bitmap = new SKBitmap(32, 16);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var blue = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(16, 0, 16, 16, blue);
        }

        using SKImage image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 95).ToArray();
    }

    /// <summary>A small green PNG, encoded as a picture in a file would be.</summary>
    private static byte[] GreenPng()
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(new SKColor(0, 0x80, 0));
        using SKImage image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 95).ToArray();
    }

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(SlideViewerWindow Window, SlideViewerViewModel Viewer)> ShowAsync(
        WindowHarness harness, string name, FlowDirection direction = FlowDirection.LeftToRight)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, name)));
        SlideViewerViewModel viewer = Assert.IsType<SlideViewerReady>(opening.Value).Viewer;
        var window = new SlideViewerWindow(viewer) { FlowDirection = direction };
        window.Show(harness.Window);
        Render(window);
        return (window, viewer);
    }

    private static void Render(Avalonia.Controls.Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame())
        {
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A point on slide <paramref name="slide"/>, in points, where the window shows it.</summary>
    private static Point OnWindow(Avalonia.Controls.Window window, SlidesView slides, int slide, Point onSlide)
    {
        Rect bounds = slides.SlideBounds(slide);
        double scale = bounds.Width / 720;   // the deck's slides are 720 points wide
        return slides.TranslatePoint(new Point(bounds.X + (onSlide.X * scale), bounds.Y + (onSlide.Y * scale)), window)!.Value;
    }

    private static Color Sample(Avalonia.Controls.Window window, SlidesView slides, int slide, Point onSlide)
    {
        Point at = OnWindow(window, slides, slide, onSlide);
        using var frame = window.CaptureRenderedFrame()!;
        using var pixels = frame.Lock();
        int x = (int)(at.X * frame.PixelSize.Width / window.Bounds.Width);
        int y = (int)(at.Y * frame.PixelSize.Height / window.Bounds.Height);
        byte[] pixel = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(pixels.Address + (y * pixels.RowBytes) + (x * 4), pixel, 0, 4);
        return pixels.Format == PixelFormat.Rgba8888
            ? Color.FromRgb(pixel[0], pixel[1], pixel[2])
            : Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static void Collect(WeakReference context)
    {
        UnloadedContext.WaitCollected(context, () => Dispatcher.UIThread.RunJobs());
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

    private static void Press(Avalonia.Controls.Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
