using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Finding text in a PDF, with the real PDF viewer and PDFium (docs/adr/0061).</summary>
public sealed class PageFindTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-pdf-find-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public PageFindTests() =>
        File.WriteAllBytes(Path.Combine(_folder, "doc.pdf"), PdfBytes.Text(
            (300, 400, 0, [(20, 350, "nothing to see")]),
            (300, 400, 0, [(20, 350, "first line"), (20, 40, "find the needle low on the page")]),
            (300, 400, 0, [(20, 350, "a needle and another needle")])));

    [Fact]
    public Task FindNextGoesPageByPageAndMarksTheWords() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (PageViewerWindow window, PageViewerViewModel viewer) = await ShowAsync(harness);
        PagesView pages = window.FindControl<PagesView>("Pages")!;
        Assert.True(viewer.CanFind);

        Press(window, PhysicalKey.F7);
        Assert.True(viewer.Find.IsOpen);
        window.KeyTextInput("needle");
        Press(window, PhysicalKey.Enter);

        await WindowHarness.Until(() => viewer.Found is not null);
        Render(window);
        Assert.Equal(viewer.Strings.ViewerFindPosition(1, 3), viewer.Find.Status);
        PageFound found = viewer.Found!.Value;
        Assert.Equal(1, found.Page);
        Assert.Equal(found, pages.Found);

        // One box, on its line near the bottom of the page: 40 pt from the bottom is about 360 from the top.
        Assert.Single(found.Boxes);
        Assert.InRange(found.Boxes[0].Bottom, 350, 365);
        Assert.InRange(found.Boxes[0].Right - found.Boxes[0].Left, 20, 60);
        Assert.Equal(1, pages.CurrentPage);
        Snapshots.Save(window, "viewer-find-pdf");

        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Found?.Page == 2);
        int firstOnPage = viewer.Found!.Value.Start;
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindPosition(3, 3));
        Assert.Equal(2, viewer.Found!.Value.Page);
        Assert.True(viewer.Found.Value.Start > firstOnPage);   // the second needle on the same line
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindPositionWrappedStart(1, 3));
        Assert.Equal(1, viewer.Found!.Value.Page);

        // What is typed in the box stays there; Esc closes the bar, and the mark with it.
        Press(window, PhysicalKey.Minus);
        window.KeyTextInput("-");
        Assert.Equal("needle-", viewer.Find.Text);
        Press(window, PhysicalKey.Escape);
        Assert.Null(pages.Found);
        Assert.True(window.IsVisible);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task ClosingTheViewerEndsASearchThatIsRunning() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (PageViewerWindow window, PageViewerViewModel viewer) = await ShowAsync(harness);

        viewer.Find.Text = "needle";
        Task finding = viewer.FindAsync(forward: true);
        window.Close();
        await viewer.Closed;
        await finding;

        Assert.False(viewer.Find.IsSearching);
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

    private async Task<(PageViewerWindow Window, PageViewerViewModel Viewer)> ShowAsync(WindowHarness harness)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "doc.pdf")));
        PageViewerViewModel viewer = Assert.IsType<PageViewerReady>(opening.Value).Viewer;
        var window = new PageViewerWindow(viewer);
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

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
