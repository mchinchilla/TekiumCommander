using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Viewing;
using Tekium.Commander.FileSystem;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Selecting across paragraphs, lists and tables with the real mouse and Markdown viewer, and copying (docs/adr/0068).</summary>
[Collection("Clipboard")]   // one for the whole process: these classes take turns
public sealed class RichTextCopyTests : IDisposable
{
    private static readonly string Break = Environment.NewLine;
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-rich-copy-").FullName;

    // Rows of the view: 0 heading, 1 paragraph in three runs, 2 and 3 list, 4 table, 5 two lines, 6 right to left.
    private const string Notes = """
        # Notes

        Plain **bold** end

        1. first item
        2. second item

        | Key | Does |
        |-----|------|
        | F7 | finds |

        upper line\
        lower line

        שלום עולם

        """;

    [Fact]
    public Task DraggingAcrossAListAndATableCopiesThem() => RunAsync(Notes, async (window, viewer, _) =>
    {
        Drag(window, At(window, 1, 0, 6), At(window, 4, 3, 5));
        Snapshots.Save(window, "viewer-rich-selection");

        Assert.Equal(
            string.Join(Break, "bold end", "1. first item", "2. second item", "Key\tDoes", "F7\tfinds"),
            await CopiedAsync(window));

        // The same backwards; and what is drawn is each paragraph's part.
        Drag(window, At(window, 3, 0, 6), At(window, 1, 0, 6));
        Assert.Equal(string.Join(Break, "bold end", "1. first item", "2. second"), await CopiedAsync(window));
        Assert.Equal((6, 14), Text(window, 1, 0).Selected);
        Assert.Equal((0, 6), Text(window, 3, 0).Selected);
        Assert.Equal((0, 0), Text(window, 4, 0).Selected);
    });

    [Fact]
    public Task WithinACellAndAcrossOnesOfARow() => RunAsync(Notes, async (window, viewer, _) =>
    {
        Drag(window, At(window, 4, 3, 1), At(window, 4, 3, 4));
        Assert.Equal("ind", await CopiedAsync(window));
        Drag(window, At(window, 4, 2, 0), At(window, 4, 3, 4));
        Assert.Equal("F7\tfind", await CopiedAsync(window));

        // Clicked in the empty part of its cell, it is still that cell.
        Point cell = At(window, 4, 0, 0);
        Click(window, new Point(cell.X + 100, cell.Y));
        Assert.Equal(new DocumentPlace(4, 0, 3), viewer.Selection!.Value.Caret);
    });

    [Fact]
    public Task ALineBrokenInsideAParagraphKeepsItsPlaces() => RunAsync(Notes, async (window, viewer, _) =>
    {
        Assert.Equal("upper line\nlower line", Text(window, 5, 0).Whole);
        Assert.True(At(window, 5, 0, 11).Y > At(window, 5, 0, 0).Y + 5, "the second line is not below the first");

        Drag(window, At(window, 5, 0, 6), At(window, 5, 0, 16));
        Assert.Equal("line" + Break + "lower", await CopiedAsync(window));

        // Past the end of the first line is its end, not the start of the second.
        Point first = At(window, 5, 0, 0);
        Click(window, new Point(first.X + 300, first.Y));
        Assert.Equal(new DocumentPlace(5, 0, 10), viewer.Selection!.Value.Caret);
    });

    [Fact]
    public Task TwoClicksTakeTheWordThreeTheParagraphAndShiftExtends() => RunAsync(Notes, async (window, viewer, _) =>
    {
        Point at = At(window, 1, 0, 7);   // a word that is a run of its own
        Click(window, at);
        Assert.True(viewer.Selection!.Value.IsEmpty);
        Click(window, at);
        Assert.Equal("bold", await CopiedAsync(window));
        Click(window, at);
        Assert.Equal("Plain bold end", await CopiedAsync(window));

        Click(window, At(window, 3, 0, 6), RawInputModifiers.Shift);
        Assert.Equal(string.Join(Break, "Plain bold end", "1. first item", "2. second"), await CopiedAsync(window));
    });

    [Fact]
    public Task RightToLeftTextIsTakenByWord() => RunAsync(Notes, async (window, viewer, _) =>
    {
        DocumentTextBlock text = Text(window, 6, 0);
        Assert.Equal("שלום עולם", text.Whole);
        Rect word = text.TextLayout.HitTestTextRange(5, 4).First();
        Point at = text.TranslatePoint(word.Center, window)!.Value;

        Click(window, at);
        Click(window, at);

        Assert.Equal("עולם", await CopiedAsync(window));
    });

    [Fact]
    public Task ADragMayStartBesideTheSheetAndPastTheBottomScrolls()
    {
        var text = new StringBuilder();
        for (int i = 1; i <= 400; i++)
        {
            text.Append("Paragraph ").Append(i).Append(" says little.\n\n");
        }

        return RunAsync(text.ToString(), async (window, viewer, scroller) =>
        {
            Point corner = scroller.TranslatePoint(default, window)!.Value;
            var from = new Point(corner.X + 3, At(window, 0, 0, 0).Y);
            var below = new Point(from.X + 200, window.Bounds.Height + 80);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(below, RawInputModifiers.LeftMouseButton);

            await WindowHarness.Until(() => viewer.Selection is { } selection && selection.End.Item > 60);

            window.MouseUp(below, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(scroller.Offset.Y > 0);
            Assert.Equal(default, viewer.Selection!.Value.Start);
            Assert.StartsWith("Paragraph 1 says little." + Break + "Paragraph 2 ", await CopiedAsync(window), StringComparison.Ordinal);
            // The rows that came into view while dragging show it too.
            Assert.All(window.GetVisualDescendants().OfType<DocumentBlockView>().Where(view => view.Item!.Index < viewer.Selection!.Value.End.Item),
                view => Assert.Equal((0, view.Texts[0].Whole.Length), view.Texts[0].Selected));
        });
    }

    [Fact]
    public Task SelectAllTheMenuAndTheLimit() => RunAsync(Notes, async (window, viewer, scroller) =>
    {
        ViewerMenu menu = Assert.IsType<ViewerMenu>(scroller.ContextMenu);
        Point at = At(window, 1, 0, 2);
        RightClick(window, at);
        Assert.True(menu.IsOpen);
        Assert.False(menu.Copy.IsEnabled);
        menu.Close();
        await window.Clipboard!.SetTextAsync("before");
        await window.CopyAsync();
        Assert.Equal("before", await window.Clipboard!.TryGetTextAsync());

        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        RightClick(window, at);
        Assert.True(menu.Copy.IsEnabled);
        menu.Close();
        string? all = await CopiedAsync(window);
        Assert.StartsWith("Notes" + Break + "Plain bold end", all, StringComparison.Ordinal);
        Assert.EndsWith("שלום עולם", all, StringComparison.Ordinal);

        Assert.Null(await viewer.CopyAsync(maxChars: 8));
        Assert.Equal(viewer.Strings.ViewerCopyTooLong(8), viewer.CopyNotice);
    });

    [Fact]
    public Task ZoomKeepsTheSelectionAndTheFindBoxItsKeys() => RunAsync(Notes, async (window, viewer, _) =>
    {
        Drag(window, At(window, 1, 0, 6), At(window, 1, 0, 10));
        window.ZoomIn();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((6, 10), Text(window, 1, 0).Selected);

        Press(window, PhysicalKey.F7);
        window.KeyTextInput("typed");
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal((6, 10), Text(window, 1, 0).Selected);
        await Task.CompletedTask;
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Task RunAsync(string markdown, Func<RichTextViewerWindow, RichTextViewerViewModel, ScrollViewer, Task> test) => UiThread.Run(async () =>
    {
        string file = Path.Combine(_folder, "notes.md");
        await File.WriteAllTextAsync(file, markdown);
        using var harness = new WindowHarness(
            new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()),
            VfsPath.Local(_folder),
            plugins: Path.Combine(AppContext.BaseDirectory, "viewer-plugins"));
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(file));
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerReady>(opening.Value).Viewer;
        var window = new RichTextViewerWindow(viewer);
        window.Show(harness.Window);
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame())
        {
        }

        await test(window, viewer, window.FindControl<ScrollViewer>("Scroller")!);
        window.Close();
        await viewer.Closed;
    });

    private static DocumentTextBlock Text(Window window, int item, int paragraph) =>
        window.GetVisualDescendants().OfType<DocumentBlockView>().Single(view => view.Item!.Index == item).Texts[paragraph];

    /// <summary>Just inside a character, in the window.</summary>
    private static Point At(Window window, int item, int paragraph, int index)
    {
        DocumentTextBlock text = Text(window, item, paragraph);
        return text.TranslatePoint(text.PointOf(index), window)!.Value;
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

    private static async Task<string?> CopiedAsync(RichTextViewerWindow window)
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
