using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>F3 on a Word document, with the real Word viewer loaded as a plugin (docs/adr/0038).</summary>
public sealed class RichTextViewerWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-docx-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public RichTextViewerWindowTests()
    {
        File.WriteAllBytes(Path.Combine(_folder, "report.docx"), Report());
        File.WriteAllBytes(Path.Combine(_folder, "long.docx"), Long(20_000));
        using ZipArchive zip = ZipFile.Open(Path.Combine(_folder, "a.zip"), ZipArchiveMode.Create);
        using Stream inside = zip.CreateEntry("inside.docx", CompressionLevel.Optimal).Open();
        inside.Write(Report());
    }

    [Fact]
    public Task F3OpensAWordDocumentAndEscClosesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        Select(harness.ViewModel.Left, "report.docx");

        Press(harness.Window, PhysicalKey.F3);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<RichTextViewerWindow>().Any());

        RichTextViewerWindow window = harness.Window.OwnedWindows.OfType<RichTextViewerWindow>().Single();
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerViewModel>(window.DataContext);
        Assert.Equal("DOCX", viewer.FormatName);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageZoom(1.0), viewer.ZoomText);
        await PicturesDecodedAsync(window, viewer, 1);

        string text = ShownText(window);
        Assert.Contains("Quarterly report", text, StringComparison.Ordinal);
        Assert.Contains("Revenue grew", text, StringComparison.Ordinal);
        Assert.Contains("North", text, StringComparison.Ordinal);
        Assert.Equal(["1.", "2."], Markers(window));

        // The picture: blue on its left half, red on its right.
        DocumentPictureView picture = window.GetVisualDescendants().OfType<DocumentPictureView>().First(view => view.Bitmap is not null);
        Assert.Equal(Colors.Blue, Sample(window, picture, 0.25));
        Assert.Equal(Colors.Red, Sample(window, picture, 0.75));
        Assert.Equal(harness.ViewModel.Strings.ViewerDocumentPictureNotShown,
            window.GetVisualDescendants().OfType<DocumentPictureView>().Single(view => view.Bitmap is null).Problem);
        Snapshots.Save(window, "viewer-docx");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;

        Assert.Empty(harness.ViewModel.Viewers!.Open);
        Assert.Equal(0, viewer.Pictures.Decoded);
    });

    [Fact]
    public Task TheKeysZoomAndTheTextGrowsWithIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (RichTextViewerWindow window, RichTextViewerViewModel viewer) = await ShowAsync(harness, "report.docx");
        double before = FirstBodySize(window);

        Press(window, PhysicalKey.Equal);
        Press(window, PhysicalKey.Equal);
        Assert.Equal(1.25, window.Zoom, 3);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageZoom(1.25), viewer.ZoomText);
        Render(window);
        Assert.Equal(before * 1.25, FirstBodySize(window), 3);

        Press(window, PhysicalKey.Minus);
        Assert.Equal(1.1, window.Zoom, 3);
        Press(window, PhysicalKey.Digit0);
        Assert.Equal(1, window.Zoom, 3);
        window.Close();
    });

    [Fact]
    public Task AWholeWordDocumentIsCopiedWithItsListAndTable() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (RichTextViewerWindow window, RichTextViewerViewModel viewer) = await ShowAsync(harness, "report.docx");

        viewer.SelectAll();
        string copied = (await viewer.CopyAsync())!;

        string[] lines = copied.Split(Environment.NewLine);
        Assert.Equal("Quarterly report", lines[0]);
        Assert.Contains(lines, line => line.StartsWith("1. ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("North\t", StringComparison.Ordinal));
        window.Close();
    });

    [Fact]
    public Task ALongDocumentBuildsOnlyWhatIsInView() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (RichTextViewerWindow window, RichTextViewerViewModel viewer) = await ShowAsync(harness, "long.docx");
        Assert.Equal(20_000, viewer.Items.Count);
        Assert.InRange(window.GetVisualDescendants().OfType<DocumentBlockView>().Count(), 1, 200);
        Assert.Contains("Paragraph 1 ", ShownText(window), StringComparison.Ordinal);

        Press(window, PhysicalKey.End);
        Render(window);
        Render(window);

        Assert.Contains("Paragraph 20000 ", ShownText(window), StringComparison.Ordinal);
        Assert.InRange(window.GetVisualDescendants().OfType<DocumentBlockView>().Count(), 1, 200);
        window.Close();
    });

    [Fact]
    public Task UnloadingTheWordPluginLeavesItsViewersOpenAndItIsCollected() => UiThread.Run(async () =>
    {
        // The document is plain data once opened: nothing of the plugin is left in the window.
        using WindowHarness harness = await OpenAsync();
        (RichTextViewerWindow window, RichTextViewerViewModel viewer) = await ShowAsync(harness, "report.docx");

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.viewer.docx", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.False(viewer.Closed.IsCompleted);
        Assert.True(window.IsVisible);
        Collect(context);
        Assert.False(context.IsAlive, "the Word viewer's context is still referenced by an open document");
        Assert.Contains("Quarterly report", ShownText(window), StringComparison.Ordinal);
        window.Close();
    });

    [Fact]
    public Task UnloadingTheArchivesPluginLeavesADocumentFromAZipOpen() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        harness.Catalog.TryGetArchiveScheme("a.zip", out string? scheme);
        VfsPath inside = new VfsPath(scheme!, "/inside.docx") with { Container = new VfsContainer(VfsPath.Local(Path.Combine(_folder, "a.zip"))) };
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(inside);
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerReady>(opening.Value).Viewer;
        var window = new RichTextViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(window.IsVisible);
        opening = default;
        Collect(context);
        Assert.False(context.IsAlive, "the archives plugin's context is still referenced by a document read from a zip");
        window.Close();
    });

    [Fact]
    public async Task APictureLargerThanTheImageViewerDecodesIsRefusedBeforeDecoding()
    {
        // The bytes are a small PNG; the header the plugin read says it is huge: the size decides, not the bytes.
        using var pictures = new DocumentPictures("not shown");
        var huge = new DocumentImage(ImageEncoding.Png, Halves(), 100, 50) { PixelWidth = 20_000, PixelHeight = 10_000 };

        Assert.Null(await pictures.AcquireAsync(huge, 200));
        Assert.Equal(0, pictures.Decoded);
    }

    /// <summary>
    /// A decode that is done before its await looks (a fast picture on a busy machine) is kept: the entry it fills must
    /// already be there. It was not, and the picture was dropped as "let go while decoding".
    /// </summary>
    [Fact]
    public Task APictureDecodedBeforeItsAwaitLooksIsKept() => UiThread.Run(async () =>
    {
        using var pictures = new DocumentPictures("not shown", (content, width) => Task.FromResult(ImageDecoding.DecodeToWidth(content, width)));
        var image = new DocumentImage(ImageEncoding.Png, Halves(), 100, 50) { PixelWidth = 400, PixelHeight = 200 };

        Avalonia.Media.Imaging.Bitmap? bitmap = await pictures.AcquireAsync(image, 200);

        Assert.True(bitmap is not null, pictures.LastFailure);
        Assert.Equal(1, pictures.Decoded);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A heading, text with styles, a numbered list, a table, a picture and one the app cannot decode.</summary>
    private static byte[] Report()
    {
        string styles =
            "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>" +
            "<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:rPr><w:b/><w:sz w:val=\"32\"/></w:rPr></w:style>";
        string numbering =
            "<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"%1.\"/></w:lvl></w:abstractNum>" +
            "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>";
        string body =
            "<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t>Quarterly report</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t xml:space=\"preserve\">Revenue grew </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>twelve</w:t></w:r>" +
            "<w:r><w:rPr><w:i/><w:color w:val=\"C00000\"/></w:rPr><w:t xml:space=\"preserve\"> percent</w:t></w:r><w:r><w:t>.</w:t></w:r></w:p>" +
            "<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr><w:r><w:t>Hire two people</w:t></w:r></w:p>" +
            "<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr><w:r><w:t>Open the second office</w:t></w:r></w:p>" +
            "<w:tbl><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid>" +
            "<w:tr><w:tc>" + DocxBytes.Paragraph("Region") + "</w:tc><w:tc>" + DocxBytes.Paragraph("Sales") + "</w:tc></w:tr>" +
            "<w:tr><w:tc>" + DocxBytes.Paragraph("North") + "</w:tc><w:tc>" + DocxBytes.Paragraph("120") + "</w:tc></w:tr></w:tbl>" +
            Drawing("rIdPicture", 240, 120) + Drawing("rIdMetafile", 100, 50) +
            DocxBytes.Paragraph("The end.");
        return DocxBytes.Document(
            body,
            styles,
            numbering,
            [("rIdPicture", "image", "media/halves.png", false), ("rIdMetafile", "image", "media/chart.emf", false)],
            [("media/halves.png", Halves()), ("media/chart.emf", [1, 0, 0, 0, 0x6C, 0, 0, 0])]);
    }

    private static byte[] Long(int paragraphs)
    {
        var body = new StringBuilder();
        for (int i = 1; i <= paragraphs; i++)
        {
            body.Append(DocxBytes.Paragraph("Paragraph " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of a long document."));
        }

        return DocxBytes.Document(body.ToString());
    }

    private static string Drawing(string relationshipId, double widthPoints, double heightPoints) =>
        $"<w:p><w:r><w:drawing><wp:inline><wp:extent cx=\"{(long)(widthPoints * 12700)}\" cy=\"{(long)(heightPoints * 12700)}\"/><a:graphic><a:graphicData><pic:pic><pic:blipFill>" +
        $"<a:blip r:embed=\"{relationshipId}\"/></pic:blipFill></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>";

    private static byte[] Halves()
    {
        using var bitmap = new SKBitmap(400, 200);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var blue = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(0, 0, 200, 200, blue);
        }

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

    private async Task<(RichTextViewerWindow Window, RichTextViewerViewModel Viewer)> ShowAsync(WindowHarness harness, string name)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, name)));
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerReady>(opening.Value).Viewer;
        var window = new RichTextViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);
        return (window, viewer);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame())
        {
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static async Task PicturesDecodedAsync(Window window, RichTextViewerViewModel viewer, int count)
    {
        Render(window);
        await WindowHarness.Until(() => viewer.Pictures.Decoded >= count, () => $"Decoded {viewer.Pictures.Decoded} of {count} pictures; last failure: {viewer.Pictures.LastFailure ?? "none"}.");
        Render(window);
    }

    /// <summary>The text of every paragraph built now, in order.</summary>
    private static string ShownText(Window window)
    {
        var text = new StringBuilder();
        foreach (DocumentTextBlock block in window.GetVisualDescendants().OfType<DocumentTextBlock>())
        {
            foreach (Inline inline in block.Inlines ?? [])
            {
                text.Append(inline is Run run ? run.Text : " ");
            }

            text.Append(' ');
        }

        return text.ToString();
    }

    /// <summary>The list markers built now, in order.</summary>
    private static List<string?> Markers(Window window) =>
        [.. window.GetVisualDescendants().OfType<DocumentBlockView>()
            .Select(view => view.Child)
            .OfType<Grid>()
            .Select(grid => grid.Children.OfType<TextBlock>().FirstOrDefault(child => child is not DocumentTextBlock)?.Text)
            .Where(marker => marker is not null)];   // a table is a grid too, of cells

    /// <summary>The font size of the first body paragraph (the one after the heading).</summary>
    private static double FirstBodySize(Window window) =>
        window.GetVisualDescendants().OfType<DocumentTextBlock>().Skip(1).First().FontSize;

    /// <summary>The colour across a picture, at mid height: it is drawn from the start of its line.</summary>
    private static Color Sample(Window window, DocumentPictureView picture, double across)
    {
        double width = Math.Min(picture.Wanted.Width, picture.Bounds.Width);
        Point at = picture.TranslatePoint(new Point(width * across, picture.Bounds.Height / 2), window)!.Value;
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

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
