using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Diffing;
using Tekium.Commander.Core.Search;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Selecting on one side of two files compared, with the real mouse and keys, and copying it (docs/adr/0068).</summary>
[Collection("Clipboard")]   // one for the whole process: these classes take turns
public sealed class DiffCopyTests
{
    private static readonly string Break = Environment.NewLine;

    // Rows: 0 same, 1 changed, 2 and 3 only on the right, 4 same, 5 only on the left.
    private static readonly string[] Before = ["same one", "old\tline", "same two", "gone"];
    private static readonly string[] After = ["same one", "new line", "added a", "added b", "same two"];

    [Fact]
    public Task EachSideCopiesItsOwnFileWithoutTheEmptyRows() => RunAsync(async (window, diff, lines) =>
    {
        Assert.Equal(6, diff.Rows!.Count);
        Assert.Equal(DiffRowKind.Inserted, diff.Rows[2].Kind);

        // Across the rows that only face the other side, and with the file's tab.
        Drag(window, At(window, diff.Left, 0, 5), At(window, diff.Left, 4, 4));
        Snapshots.Save(window, "viewer-diff-selection");
        Assert.Equal("one" + Break + "old\tline" + Break + "same", await CopiedAsync(window));

        Drag(window, At(window, diff.Right, 1, 4), At(window, diff.Right, 3, 5));
        Assert.Equal("line" + Break + "added a" + Break + "added", await CopiedAsync(window));
        Assert.Null(diff.Left.Selection);   // one selection for the window
    });

    [Fact]
    public Task ADragStaysOnTheSideItBeganOn() => RunAsync(async (window, diff, lines) =>
    {
        Drag(window, At(window, diff.Left, 0, 0), At(window, diff.Right, 1, 3));

        Assert.Null(diff.Right.Selection);
        Assert.Equal("same one" + Break + "old\tline", await CopiedAsync(window));
    });

    [Fact]
    public Task WhereASideHasNoLineIsTheEndOfTheOneAbove() => RunAsync(async (window, diff, lines) =>
    {
        Drag(window, At(window, diff.Left, 3, 0), At(window, diff.Left, 4, 4));
        Assert.Equal(new TextPosition(1, int.MaxValue), diff.Left.Selection!.Value.Start);
        Assert.Equal(Break + "same", await CopiedAsync(window));

        // Past the end of a line, and below the last row.
        Point last = At(window, diff.Right, 4, 0);
        Drag(window, new Point(last.X + 300, At(window, diff.Right, 3, 0).Y), new Point(last.X + 300, last.Y + 200));
        Assert.Equal(Break + "same two", await CopiedAsync(window));
    });

    [Fact]
    public Task WordsLinesAndShift() => RunAsync(async (window, diff, lines) =>
    {
        Point at = At(window, diff.Right, 2, 2);
        Click(window, at);
        Assert.Null(diff.SelectedSide);
        Click(window, at);
        Assert.Equal("added", await CopiedAsync(window));
        Click(window, at);
        Assert.Equal("added a", await CopiedAsync(window));
        Click(window, At(window, diff.Right, 4, 4), RawInputModifiers.Shift);
        Assert.Equal("added a" + Break + "added b" + Break + "same", await CopiedAsync(window));
    });

    [Fact]
    public Task ClickingTwiceOrMoreWhereASideHasNoLineSelectsNothing() => RunAsync(async (window, diff, lines) =>
    {
        Point empty = At(window, diff.Left, 3, 0);
        Click(window, empty);
        Click(window, empty);
        Assert.Null(diff.SelectedSide);
        Click(window, empty);
        Assert.Null(diff.SelectedSide);
        await Task.CompletedTask;
    });

    [Fact]
    public Task CopyingOneSideStopsTheCopyOfTheOther() => UiThread.Run(async () =>
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The documents are the viewer's, which disposes them when it closes.
#pragma warning disable CA2000
        var left = new ScriptedTextDocument(Before) { Hold = release.Task };
        var diff = new DiffViewerViewModel(left, new ScriptedTextDocument(After), "a.txt", "/a.txt", "b.txt", "/b.txt", [], Formats.Invariant(), _ => { });
#pragma warning restore CA2000
        diff.SelectAll();
        Task<string?> first = diff.CopyAsync();
        diff.ActiveSide = diff.Right;
        diff.SelectAll();

        Assert.Equal(string.Join(Break, After), await diff.CopyAsync());
        release.SetResult();
        Assert.Null(await first);   // it would have replaced the newer copy on the clipboard
        Assert.Null(diff.CopyNotice);
        await diff.CloseAsync();
    });

    [Fact]
    public Task SelectAllTakesTheSideLastClicked() => RunAsync(async (window, diff, lines) =>
    {
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal(string.Join(Break, Before), await CopiedAsync(window));

        // The menu opened on the right: it still copies the left's selection, and selects all of the right.
        ViewerMenu menu = Assert.IsType<ViewerMenu>(lines.ContextMenu);
        Point right = At(window, diff.Right, 0, 2);
        window.MouseDown(right, MouseButton.Right);
        window.MouseUp(right, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.True(menu.IsOpen);
        Assert.True(menu.Copy.IsEnabled);
        Assert.Same(diff.Left, diff.SelectedSide);
        menu.Close();
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal(string.Join(Break, After), await CopiedAsync(window));
    });

    [Fact]
    public Task WithNothingSelectedTheClipboardStaysAndTooMuchSaysSo() => RunAsync(async (window, diff, lines) =>
    {
        await window.Clipboard!.SetTextAsync("before");
        Click(window, At(window, diff.Left, 0, 2));
        await window.CopyAsync();
        Assert.Equal("before", await window.Clipboard!.TryGetTextAsync());

        diff.SelectAll();
        Assert.Null(await diff.Left.CopyAsync(maxChars: 5));
        Assert.Equal(diff.Strings.ViewerCopyTooLong(5), diff.CopyNotice);
        Click(window, At(window, diff.Right, 0, 2));
        Assert.Null(diff.CopyNotice);
    });

    [Fact]
    public Task ScrolledSidewaysTheColumnsAreStillThoseUnderThePointer()
    {
        string wide = string.Concat(Enumerable.Range(100, 200).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return RunAsync([wide], [wide + "!"], async (window, diff, lines) =>
        {
            await WindowHarness.Until(() => lines.MaxLeftOffset > 0);
            lines.ScrollColumns(30);
            Dispatcher.UIThread.RunJobs();
            Assert.True(lines.LeftOffset > 0);

            foreach (TextViewerViewModel side in new[] { diff.Left, diff.Right })
            {
                Drag(window, At(window, side, 0, 36), At(window, side, 0, 45));
                Assert.Equal(wide[36..45], await CopiedAsync(window));
            }
        });
    }

    [Fact]
    public Task DraggingPastTheBottomScrolls()
    {
        string[] many = [.. Enumerable.Range(0, 2000).Select(i => "line " + i.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        return RunAsync(many, ["other", .. many], async (window, diff, lines) =>
        {
            Point from = At(window, diff.Right, 1, 0);
            var below = new Point(from.X + 20, window.Bounds.Height + 100);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(below, RawInputModifiers.LeftMouseButton);

            await WindowHarness.Until(() => lines.TopLine > 20);

            Assert.True(diff.Right.Selection!.Value.End.Line > 20);
            window.MouseUp(below, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            double top = lines.TopLine;
            await Task.Delay(150, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(top, lines.TopLine);   // released: it no longer scrolls
        });
    }

    private static Task RunAsync(Func<DiffViewerWindow, DiffViewerViewModel, DiffLinesView, Task> test) => RunAsync(Before, After, test);

    private static Task RunAsync(string[] left, string[] right, Func<DiffViewerWindow, DiffViewerViewModel, DiffLinesView, Task> test) => UiThread.Run(async () =>
    {
        // The documents are the viewer's, which disposes them when it closes.
#pragma warning disable CA2000
        var diff = new DiffViewerViewModel(new ScriptedTextDocument(left), new ScriptedTextDocument(right), "a.txt", "/a.txt", "b.txt", "/b.txt", [], Formats.Invariant(), _ => { });
#pragma warning restore CA2000
        var window = new DiffViewerWindow(diff);
        window.Show();
        diff.Start();
        await WindowHarness.Until(() => !diff.IsComparing && diff.Left.LineAt(0) is not null && diff.Right.LineAt(0) is not null);
        DiffLinesView lines = window.FindControl<DiffLinesView>("Lines")!;
        lines.ScrollToStart();
        Dispatcher.UIThread.RunJobs();

        await test(window, diff, lines);

        window.Close();
        await diff.Closed;
    });

    private static Point At(DiffViewerWindow window, TextViewerViewModel side, int row, int column)
    {
        DiffLinesView lines = window.FindControl<DiffLinesView>("Lines")!;
        return lines.TranslatePoint(lines.PointOf(side, row, column), window)!.Value;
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

    private static async Task<string?> CopiedAsync(DiffViewerWindow window)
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
