using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Selecting text in the text viewer with the real mouse and keys, and copying it (docs/adr/0068).</summary>
[Collection("Clipboard")]   // one for the whole process: these classes take turns
public sealed class TextCopyTests
{
    private static readonly string Break = Environment.NewLine;

    [Fact]
    public Task DraggingSelectsAndTheCopyKeepsTheTabs() => UiThread.Run(async () =>
    {
        // Shown as "a   b": the drag ends by columns, the copy by the file's characters.
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("a\tb", "", "日本語 text", "last");

        Drag(window, At(window, viewer, 0, 0), At(window, viewer, 2, 2));
        Snapshots.Save(window, "viewer-text-selection");

        Assert.Equal("a\tb" + Break + Break + "日本", await CopiedAsync(window));
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task ADragMayStartWhereNothingIsDrawn() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("one", "", "three");
        Point empty = At(window, viewer, 1, 0);

        // Well past the end of the first line, and then on the empty one and below the last.
        Drag(window, new Point(empty.X + 400, At(window, viewer, 0, 0).Y), At(window, viewer, 2, 2));
        Assert.Equal(Break + Break + "th", await CopiedAsync(window));
        Drag(window, new Point(empty.X + 400, empty.Y), new Point(empty.X + 400, empty.Y + 300));
        Assert.Equal(Break + "three", await CopiedAsync(window));
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task DraggingBackwardsSelectsTheSame() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("hello", "world");

        Drag(window, At(window, viewer, 1, 2), At(window, viewer, 0, 3));

        Assert.Equal("lo" + Break + "wo", await CopiedAsync(window));
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task TwoClicksTakeTheWordAndThreeTheLine() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("var some_name = 1;");
        Point at = At(window, viewer, 0, 6);

        Click(window, at);
        Assert.True(viewer.Selection!.Value.IsEmpty);
        Click(window, at);
        Assert.Equal("some_name", await CopiedAsync(window));
        Click(window, at);
        Assert.Equal("var some_name = 1;", await CopiedAsync(window));
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task ShiftAndAClickExtendTheSelection() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("one two three", "four");

        Click(window, At(window, viewer, 0, 4));
        Click(window, At(window, viewer, 1, 2), RawInputModifiers.Shift);

        Assert.Equal("two three" + Break + "fo", await CopiedAsync(window));
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task SelectAllCopiesLongLinesWhole() => UiThread.Run(async () =>
    {
        string longLine = new string('x', TextViewerViewModel.MaxChars * 40) + "end";   // shown cut, and past one read
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("first", longLine, "last");

        Press(window, PhysicalKey.A, RawInputModifiers.Control);

        Assert.Equal("first" + Break + longLine + Break + "last", await CopiedAsync(window));
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task DraggingPastTheBottomScrolls() => UiThread.Run(async () =>
    {
        string[] lines = new string[2000];
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = "line " + i.ToString(CultureInfo.InvariantCulture);
        }

        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync(lines);
        TextLinesView view = window.FindControl<TextLinesView>("Lines")!;
        Point from = At(window, viewer, 0, 0);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X, window.Bounds.Height + 100));

        await WindowHarness.Until(() => view.TopLine > 20);

        Assert.True(viewer.Selection!.Value.End.Line > 20);
        window.MouseUp(new Point(from.X, window.Bounds.Height + 100), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        double top = view.TopLine;
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(top, view.TopLine);   // released: it no longer scrolls
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task WithNothingSelectedTheClipboardStays() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("hello");
        await window.Clipboard!.SetTextAsync("before");

        await window.CopyAsync();
        Click(window, At(window, viewer, 0, 2));
        await window.CopyAsync();

        Assert.Equal("before", await window.Clipboard!.TryGetTextAsync());
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task TooMuchCopiesNothingAndSaysSo() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("hello", "world");
        viewer.SelectAll();

        Assert.Null(await viewer.CopyAsync(maxChars: 8));
        Assert.Equal(viewer.Strings.ViewerCopyTooLong(8), viewer.CopyNotice);

        viewer.SelectLine(0);
        Assert.Null(viewer.CopyNotice);
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task AFileThatCannotBeReadAgainSaysWhy() => UiThread.Run(async () =>
    {
        var document = new ScriptedTextDocument(["hello"]);
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync(document);
        viewer.SelectAll();
        document.Broken = true;

        Assert.Null(await viewer.CopyAsync());

        Assert.Equal(viewer.Strings.ErrorFailed(5), viewer.Problem);
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task InTheFindBoxTheKeysAreItsOwn() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("hello");
        Press(window, PhysicalKey.F7);
        window.KeyTextInput("typed");

        Press(window, PhysicalKey.A, RawInputModifiers.Control);

        Assert.Null(viewer.Selection);
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task TheMenuCopiesOnlyWhatIsSelected() => UiThread.Run(async () =>
    {
        (ViewerWindow window, TextViewerViewModel viewer) = await ShowAsync("hello");
        TextLinesView view = window.FindControl<TextLinesView>("Lines")!;
        ViewerMenu menu = Assert.IsType<ViewerMenu>(view.ContextMenu);

        RightClick(window, At(window, viewer, 0, 2));
        Assert.True(menu.IsOpen);
        Assert.False(menu.Copy.IsEnabled);
        Assert.Equal(viewer.Strings.ViewerCopy, menu.Copy.Header);
        menu.Close();
        viewer.SelectAll();
        RightClick(window, At(window, viewer, 0, 2));
        Assert.True(menu.IsOpen);
        Assert.True(menu.Copy.IsEnabled);
        menu.Close();
        await CloseAsync(window, viewer);
    });

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]    // within the tab, nearer its start
    [InlineData(3, 2)]    // nearer its end
    [InlineData(4, 2)]
    [InlineData(5, int.MaxValue)]
    public void AShownColumnGoesBackThroughTheTabs(int column, int expected) =>
        Assert.Equal(expected, TextViewerViewModel.FileColumn("a\tb", column));

    // The document is the viewer's, which disposes it when it closes.
#pragma warning disable CA2000
    private static Task<(ViewerWindow Window, TextViewerViewModel Viewer)> ShowAsync(params string[] lines) =>
        ShowAsync(new ScriptedTextDocument(lines));
#pragma warning restore CA2000

    private static async Task<(ViewerWindow Window, TextViewerViewModel Viewer)> ShowAsync(ScriptedTextDocument document)
    {
        var viewer = new TextViewerViewModel(document, "file.txt", "/file.txt", [], Formats.Invariant(), _ => { });
        var window = new ViewerWindow(viewer);
        window.Show();
        viewer.Start();
        await WindowHarness.Until(() => viewer.IsComplete && viewer.LineAt(0) is not null);
        return (window, viewer);
    }

    /// <summary>Where a column of a line on screen starts, in the window.</summary>
    private static Point At(ViewerWindow window, TextViewerViewModel viewer, int line, int column)
    {
        TextLinesView view = window.FindControl<TextLinesView>("Lines")!;
        Point point = view.PointOf(new TextPosition(line, column));
        Assert.True(line < viewer.LineCount);
        return view.TranslatePoint(point, window)!.Value;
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

    private static async Task<string?> CopiedAsync(ViewerWindow window)
    {
        await window.Clipboard!.ClearAsync();
        Press(window, PhysicalKey.C, RawInputModifiers.Control);
        await WindowHarness.Until(() => window.Clipboard!.TryGetTextAsync() is { IsCompletedSuccessfully: true, Result: not null });
        return await window.Clipboard!.TryGetTextAsync();
    }

    private static async Task CloseAsync(ViewerWindow window, TextViewerViewModel viewer)
    {
        window.Close();
        await viewer.Closed;
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
