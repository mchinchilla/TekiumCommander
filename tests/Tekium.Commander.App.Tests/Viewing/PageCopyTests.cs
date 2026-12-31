using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Search;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Selecting text on a PDF's pages with the real mouse, keys and PDFium, and copying it (docs/adr/0068).</summary>
[Collection("Clipboard")]   // one for the whole process: these classes take turns
public sealed class PageCopyTests : IDisposable
{
    private static readonly string Break = Environment.NewLine;
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-pdf-copy-").FullName;

    // Two short pages, both on screen at 100 %, and more below.
    private static readonly byte[] Short = PdfBytes.Text(
        (300, 200, 0, [(20, 150, "first line here"), (20, 120, "second line")]),
        (300, 200, 0, [(20, 150, "third on page two")]),
        (300, 200, 0, [(20, 150, "page three")]),
        (300, 200, 0, [(20, 150, "page four")]),
        (300, 200, 0, [(20, 150, "page five")]),
        (300, 200, 0, [(20, 150, "page six")]));

    [Fact]
    public Task DraggingFromOnePageToTheNextCopiesBoth() => RunAsync(Short, async (window, viewer, pages) =>
    {
        Drag(window, At(window, 0, 6), At(window, 1, 6));
        Snapshots.Save(window, "viewer-pdf-selection");

        Assert.Equal("line here" + Break + "second line" + Break + "third ", await CopiedAsync(window));
        Assert.Equal(2, viewer.MarksOn(0).Length);
        Assert.Single(viewer.MarksOn(1));
        Assert.Equal(viewer.Selection, pages.Selection);

        // And upwards.
        Drag(window, At(window, 1, 6), At(window, 0, 17));
        Assert.Equal("second line" + Break + "third ", await CopiedAsync(window));
    });

    [Fact]
    public Task ADragMayStartBesideAPageOrBetweenTwo() => RunAsync(Short, async (window, viewer, pages) =>
    {
        Point first = At(window, 0, 0);
        Point last = At(window, 1, 6);
        Point corner = pages.TranslatePoint(default, window)!.Value;

        Drag(window, new Point(corner.X + 2, first.Y), last);
        Assert.Equal("first line here" + Break + "second line" + Break + "third ", await CopiedAsync(window));

        // The space between the pages is the end of the one above.
        double between = corner.Y + 12 + (200 * 96.0 / 72) + 6;
        Drag(window, new Point(first.X, between), last);
        Assert.Equal(new PagePlace(0, int.MaxValue), viewer.Selection!.Value.Start);
        Assert.Equal(Break + "third ", await CopiedAsync(window));
    });

    [Fact]
    public Task AClickBeforeTheTextIsReadIsAnsweredOnceItIs() => RunAsync(Short, async (window, viewer, pages) =>
    {
        // Page two was never pointed at. The whole drag ends before the interface gets to take its text in.
        Point first = At(window, 0, 0);
        double down = (200 * 96.0 / 72) + 12;
        window.MouseDown(new Point(first.X, first.Y + down), MouseButton.Left);
        window.MouseMove(new Point(first.X + 400, first.Y + down), RawInputModifiers.LeftMouseButton);
        window.MouseUp(new Point(first.X + 400, first.Y + down), MouseButton.Left);
        await WindowHarness.Until(() => viewer.Selection is { IsEmpty: false });

        Assert.Equal("third on page two", await CopiedAsync(window));
    }, readFirst: 1);

    [Fact]
    public Task TwoClicksTakeTheWordThreeTheLineAndShiftExtends() => RunAsync(Short, async (window, viewer, pages) =>
    {
        Point at = At(window, 0, 7);
        Click(window, at);
        Assert.True(viewer.Selection!.Value.IsEmpty);
        Click(window, at);
        Assert.Equal("line", await CopiedAsync(window));
        Click(window, at);
        Assert.Equal("first line here", await CopiedAsync(window));

        Click(window, At(window, 1, 6), RawInputModifiers.Shift);
        Assert.Equal("first line here" + Break + "second line" + Break + "third ", await CopiedAsync(window));
    });

    [Fact]
    public Task DraggingPastTheBottomScrolls() => RunAsync(Short, async (window, viewer, pages) =>
    {
        Point from = At(window, 0, 0);
        var below = new Point(from.X, window.Bounds.Height + 60);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(below, RawInputModifiers.LeftMouseButton);

        await WindowHarness.Until(() => viewer.Selection is { } selection && selection.End.Page == 5);

        window.MouseUp(below, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(pages.Top > 0);
        Assert.Equal(new PagePlace(0, 0), viewer.Selection!.Value.Start);
    });

    [Fact]
    public Task SelectAllCopiesThePagesNeverShown() => RunAsync(Short, async (window, viewer, pages) =>
    {
        Press(window, PhysicalKey.A, RawInputModifiers.Control);

        string? copied = await CopiedAsync(window);
        Assert.StartsWith("first line here" + Break, copied, StringComparison.Ordinal);
        Assert.EndsWith(Break + "page six", copied, StringComparison.Ordinal);

        Assert.Null(await viewer.CopyAsync(maxChars: 8));
        Assert.Equal(viewer.Strings.ViewerCopyTooLong(8), viewer.CopyNotice);
    });

    [Fact]
    public Task ScannedPagesLeaveTheClipboardAsItWas() => RunAsync(PdfBytes.Pages((300, 200, 0), (300, 200, 0)), async (window, viewer, pages) =>
    {
        await window.Clipboard!.SetTextAsync("before");
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Empty(viewer.MarksOn(0));

        await window.CopyAsync();

        Assert.Equal("before", await window.Clipboard!.TryGetTextAsync());
    });

    [Fact]
    public Task TheMenuCopiesOnlyWhatIsSelectedAndTheFindBoxKeepsItsKeys() => RunAsync(Short, async (window, viewer, pages) =>
    {
        ViewerMenu menu = Assert.IsType<ViewerMenu>(pages.ContextMenu);
        Point at = At(window, 0, 0);
        RightClick(window, at);
        Assert.True(menu.IsOpen);
        Assert.False(menu.Copy.IsEnabled);
        menu.Close();
        viewer.SelectAll();
        RightClick(window, at);
        Assert.True(menu.Copy.IsEnabled);
        menu.Close();

        viewer.Select(default, default);
        Press(window, PhysicalKey.F7);
        window.KeyTextInput("typed");
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(viewer.Selection!.Value.IsEmpty);
        await Task.CompletedTask;
    });

    [Fact]
    public Task ClosingEndsACopyThatIsRunning() => RunAsync(Short, async (window, viewer, pages) =>
    {
        viewer.SelectAll();
        Task<string?> copying = viewer.CopyAsync();
        window.Close();
        await viewer.Closed;
        await copying;
        Assert.Null(viewer.CopyNotice);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>The document at 100 % in the real window, with the text of its first pages read.</summary>
    private Task RunAsync(byte[] pdf, Func<PageViewerWindow, PageViewerViewModel, PagesView, Task> test, int readFirst = 2) => UiThread.Run(async () =>
    {
        string file = Path.Combine(_folder, "doc.pdf");
        await File.WriteAllBytesAsync(file, pdf);
        using var harness = new WindowHarness(
            new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()),
            VfsPath.Local(_folder),
            plugins: Path.Combine(AppContext.BaseDirectory, "viewer-plugins"));
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(file));
        PageViewerViewModel viewer = Assert.IsType<PageViewerReady>(opening.Value).Viewer;
        var window = new PageViewerWindow(viewer);
        window.Show(harness.Window);
        PagesView pages = window.FindControl<PagesView>("Pages")!;
        pages.ActualSize();
        Dispatcher.UIThread.RunJobs();
        for (int page = 0; page < readFirst; page++)
        {
            await WindowHarness.Until(() => viewer.MapAt(page) is not null);
        }

        await test(window, viewer, pages);
        window.Close();
        await viewer.Closed;
    });

    /// <summary>Just inside the left edge of a character, in the window. Not a space: PDFium gives it no box.</summary>
    private static Point At(PageViewerWindow window, int page, int index)
    {
        PagesView pages = window.FindControl<PagesView>("Pages")!;
        return pages.TranslatePoint(pages.PointOf(new PagePlace(page, index)), window)!.Value;
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Point at, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseDown(at, MouseButton.Left, modifiers);
        window.MouseUp(at, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void RightClick(Window window, Point at)
    {
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<string?> CopiedAsync(PageViewerWindow window)
    {
        await window.Clipboard!.ClearAsync();
        Press(window, PhysicalKey.C, RawInputModifiers.Control);
        await WindowHarness.Until(() => window.Clipboard!.TryGetTextAsync() is { IsCompletedSuccessfully: true, Result: not null });
        return await window.Clipboard!.TryGetTextAsync();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
