using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Selecting a range of cells and copying it, with the real workbook viewer (docs/adr/0068).</summary>
[Collection("Clipboard")]   // one for the whole process: these classes take turns
public sealed class SheetCopyTests : IDisposable
{
    private static readonly string Break = Environment.NewLine;
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-xlsx-copy-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public SheetCopyTests()
    {
        // Row 1 is frozen, row 3 and column C are hidden, A4:B5 is merged.
        string sheet =
            "<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" state=\"frozen\"/></sheetView></sheetViews>" +
            "<cols><col min=\"3\" max=\"3\" width=\"9\" hidden=\"1\" customWidth=\"1\"/></cols>" +
            "<sheetData>" +
            Row(1, "", ("A1", "name"), ("B1", "note"), ("C1", "secret"), ("D1", "end")) +
            Row(2, "", ("A2", "two\nlines"), ("D2", "6\" pipe")) +
            Row(3, " hidden=\"1\"", ("A3", "hidden")) +
            Row(4, "", ("A4", "merged"), ("B4", "covered"), ("D4", "d4")) +
            Row(5, "", ("D5", "d5")) +
            "</sheetData><mergeCells count=\"1\"><mergeCell ref=\"A4:B5\"/></mergeCells>";
        File.WriteAllBytes(Path.Combine(_folder, "book.xlsx"), XlsxBytes.Workbook([("One", sheet, null)]));
    }

    [Fact]
    public Task ShiftAndTheArrowsGrowTheRangeAndTheSelectedCellStays() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);
        viewer.Select(0, 0);

        Press(window, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Press(window, PhysicalKey.ArrowRight, RawInputModifiers.Shift);   // over the hidden column
        Press(window, PhysicalKey.ArrowDown, RawInputModifiers.Shift);

        Assert.Equal("A1:D2", viewer.Address);
        Assert.Equal((0, 0), (viewer.SelectedRow, viewer.SelectedColumn));
        Render(window);
        Snapshots.Save(window, "viewer-xlsx-range");

        Press(window, PhysicalKey.ArrowDown);
        Assert.False(viewer.HasRange);
        Assert.Equal("A2", viewer.Address);
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task ARangeIsCopiedAsASpreadsheetPastesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);
        await window.Clipboard!.ClearAsync();

        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Press(window, PhysicalKey.C, RawInputModifiers.Control);

        // Without the hidden row and column; what a merged range covers is blank; a break or a quote is quoted.
        string expected = "name\tnote\tend" + Break + "\"two\nlines\"\t\t\"6\"\" pipe\"" + Break + "merged\t\td4" + Break + "\t\td5";
        Assert.Equal(expected, await CopiedAsync(window));
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task DraggingSelectsAndTakesMergedRangesWhole() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);
        SheetGridView grid = window.FindControl<SheetGridView>("Grid")!;
        Point from = grid.TranslatePoint(grid.CellBounds(4, 3).Center, window)!.Value;
        Point to = grid.TranslatePoint(grid.CellBounds(4, 1).Center, window)!.Value;

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);

        Assert.Equal(new CellRange(3, 0, 4, 3), viewer.Range);
        Assert.Equal("A4:D5", viewer.Address);
        Assert.Equal((4, 3), (viewer.SelectedRow, viewer.SelectedColumn));

        // A right click on it keeps it, for the menu; elsewhere it selects that cell.
        window.MouseDown(from, MouseButton.Right);
        window.MouseUp(from, MouseButton.Right);
        Assert.True(viewer.HasRange);
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task OneCellIsCopiedAsItIsShown() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);

        viewer.Select(1, 0);
        Assert.Equal("two\nlines", await viewer.CopyAsync());   // no quotes: it is not a grid
        viewer.Select(1, 1);
        Assert.Null(await viewer.CopyAsync());
        await CloseAsync(window, viewer);
    });

    [Fact]
    public Task TooMuchCopiesNothingAndSaysSo() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);
        viewer.SelectAll();

        Assert.Null(await viewer.CopyAsync(maxChars: 10));

        Assert.Equal(viewer.Strings.ViewerCopyTooLong(10), viewer.CopyNotice);
        await CloseAsync(window, viewer);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Row(int number, string attributes, params (string Address, string Text)[] cells) =>
        $"<row r=\"{number}\"{attributes}>" + string.Concat(cells.Select(cell => $"<c r=\"{cell.Address}\" t=\"inlineStr\"><is><t>{cell.Text}</t></is></c>")) + "</row>";

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(SheetViewerWindow Window, SheetViewerViewModel Viewer)> ShowAsync(WindowHarness harness)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "book.xlsx")));
        SheetViewerViewModel viewer = Assert.IsType<SheetViewerReady>(opening.Value).Viewer;
        var window = new SheetViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);
        return (window, viewer);
    }

    private static async Task<string?> CopiedAsync(Window window)
    {
        await WindowHarness.Until(() => window.Clipboard!.TryGetTextAsync() is { IsCompletedSuccessfully: true, Result: not null });
        return await window.Clipboard!.TryGetTextAsync();
    }

    private static async Task CloseAsync(SheetViewerWindow window, SheetViewerViewModel viewer)
    {
        window.Close();
        await viewer.Closed;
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
