using System.Globalization;
using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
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

/// <summary>F3 on a workbook, with the real workbook viewer loaded as a plugin (docs/adr/0039).</summary>
public sealed class SheetViewerWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-xlsx-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public SheetViewerWindowTests()
    {
        File.WriteAllBytes(Path.Combine(_folder, "budget.xlsx"), Budget());
        File.WriteAllBytes(Path.Combine(_folder, "long.xlsx"), Long(100_000));
        File.WriteAllBytes(Path.Combine(_folder, "mirrored.xlsx"), XlsxBytes.Workbook(
            [("Sheet1", "<sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"/></sheetViews>" + XlsxBytes.Data("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>"), null)]));
        using ZipArchive zip = ZipFile.Open(Path.Combine(_folder, "a.zip"), ZipArchiveMode.Create);
        using Stream inside = zip.CreateEntry("inside.xlsx", CompressionLevel.Optimal).Open();
        inside.Write(Budget());
    }

    [Fact]
    public Task F3OpensAWorkbookAndEscClosesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        Select(harness.ViewModel.Left, "budget.xlsx");

        Press(harness.Window, PhysicalKey.F3);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<SheetViewerWindow>().Any());

        SheetViewerWindow window = harness.Window.OwnedWindows.OfType<SheetViewerWindow>().Single();
        SheetViewerViewModel viewer = Assert.IsType<SheetViewerViewModel>(window.DataContext);
        Render(window);
        Assert.Equal("XLSX", viewer.FormatName);
        Assert.Equal(["Budget", "Notes"], viewer.SheetNames);   // the hidden sheet has no tab
        Assert.Equal("A2", viewer.Address);                      // below the frozen header row
        Assert.Equal("Rent", viewer.SelectedText);
        Assert.Null(viewer.Notice);

        // The fill is drawn where the cell is; the header's text is bold.
        SheetGridView grid = window.GetVisualDescendants().OfType<SheetGridView>().Single();
        Assert.Equal(Color.FromRgb(0xFF, 0xEB, 0x9C), Sample(window, grid, grid.CellBounds(0, 1)));
        Snapshots.Save(window, "viewer-xlsx");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;
        Assert.Empty(harness.ViewModel.Viewers!.Open);
    });

    [Fact]
    public Task TheArrowsMoveTheSelectionAndValuesShowAsTheirFormatsSay() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness, "budget.xlsx");

        Press(window, PhysicalKey.ArrowRight);
        Assert.Equal("B2", viewer.Address);
        Assert.Equal(1234.5.ToString("#,##0.00", CultureInfo.CurrentCulture), viewer.SelectedText);
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("B3", viewer.Address);
        Assert.StartsWith("25", viewer.SelectedText, StringComparison.Ordinal);
        Assert.EndsWith("%", viewer.SelectedText, StringComparison.Ordinal);
        Press(window, PhysicalKey.ArrowRight);
        Assert.Equal(harness.ViewModel.Strings.ViewerSheetTrue, viewer.SelectedText);

        // Down from C3 lands in the merged range C4:D5, which is selected by its first cell; down again leaves it.
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("C4", viewer.Address);
        Assert.Equal("Merged", viewer.SelectedText);
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("C6", viewer.Address);   // out of the range, past its last row

        PressWith(window, PhysicalKey.PageDown, RawInputModifiers.Control);
        Assert.Equal(1, viewer.SelectedSheet);
        Assert.Equal("Notes", viewer.Sheet.Name);
        Assert.Equal("A1", viewer.Address);
        PressWith(window, PhysicalKey.PageUp, RawInputModifiers.Control);
        Assert.Equal("Budget", viewer.Sheet.Name);

        Press(window, PhysicalKey.Equal);
        Assert.Equal(1.1, window.Zoom, 3);
        Assert.Equal(harness.ViewModel.Strings.ViewerImageZoom(1.1), viewer.ZoomText);
        Press(window, PhysicalKey.Digit0);
        Assert.Equal(1, window.Zoom, 3);
        window.Close();
    });

    [Fact]
    public Task ALongSheetScrollsToItsEndAndDrawsOnlyWhatIsInView() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness, "long.xlsx");
        SheetGridView grid = window.GetVisualDescendants().OfType<SheetGridView>().Single();
        Assert.Equal(100_000, viewer.Sheet.RowCount);

        PressWith(window, PhysicalKey.End, RawInputModifiers.Control);
        Render(window);

        Assert.Equal("B100000", viewer.Address);
        Assert.Equal("Row 100000", viewer.SelectedText);
        Assert.True(grid.VerticalOffset > 0);
        Rect cell = grid.CellBounds(99_999, 1);
        Assert.InRange(cell.Bottom, 0, grid.Bounds.Height);
        window.Close();
    });

    [Fact]
    public Task ARightToLeftSheetHasColumnAOnTheRight() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, _) = await ShowAsync(harness, "mirrored.xlsx");
        SheetGridView grid = window.GetVisualDescendants().OfType<SheetGridView>().Single();

        Rect a = grid.CellBounds(0, 0);
        Rect b = grid.CellBounds(0, 1);
        Assert.True(a.X > grid.Bounds.Width / 2, $"A1 is at {a}");
        Assert.True(b.Right <= a.X + 1, $"B1 {b} is not before A1 {a}");
        window.Close();
    });

    [Fact]
    public Task InARightToLeftInterfaceTheGridRunsAsTheSheetDoes() => UiThread.Run(async () =>
    {
        // The window mirrors around the grid; the grid itself follows the sheet's direction, not the interface's.
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, _) = await ShowAsync(harness, "budget.xlsx", FlowDirection.RightToLeft);
        SheetGridView grid = window.GetVisualDescendants().OfType<SheetGridView>().Single();
        Assert.True(OnWindow(window, grid, 0, 0).X < OnWindow(window, grid, 0, 1).X, "a left-to-right sheet was mirrored");
        Assert.Equal(Color.FromRgb(0xFF, 0xEB, 0x9C), Sample(window, grid, grid.CellBounds(0, 1)));
        window.Close();

        (window, _) = await ShowAsync(harness, "mirrored.xlsx", FlowDirection.RightToLeft);
        grid = window.GetVisualDescendants().OfType<SheetGridView>().Single();
        Assert.True(OnWindow(window, grid, 0, 0).X > OnWindow(window, grid, 0, 1).X, "a right-to-left sheet was mirrored twice");
        window.Close();
    });

    [Fact]
    public Task TheSelectionStaysInViewPastTheLastCellWithContent() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness, "budget.xlsx");
        SheetGridView grid = window.GetVisualDescendants().OfType<SheetGridView>().Single();

        for (int i = 0; i < 60; i++)
        {
            Press(window, PhysicalKey.ArrowDown);
        }

        Render(window);
        Assert.Equal("A62", viewer.Address);
        Rect cell = grid.CellBounds(viewer.SelectedRow, viewer.SelectedColumn);
        Assert.InRange(cell.Top, 0, grid.Bounds.Height);
        Assert.InRange(cell.Bottom, 0, grid.Bounds.Height);
        window.Close();
    });

    [Fact]
    public async Task ASheetCutShortSaysHowManyRowsItShowsAndOneNotReadSaysSo()
    {
        RowFormat format = Formats.Invariant();
        var workbook = new Workbook(
            "XLSX",
            1,
            [new Worksheet("Cut", new SheetCell[] { new(0, 0, 0, CellKind.Number, 1) }) { RowCount = 5, ColumnCount = 1, Truncated = true },
             new Worksheet("Unread", ReadOnlyMemory<SheetCell>.Empty) { Truncated = true },
             new Worksheet("Whole", ReadOnlyMemory<SheetCell>.Empty)],
            [],
            [new CellStyle("General")]);
        await using var viewer = new SheetViewerViewModel(workbook, "book.xlsx", "/book.xlsx", format, _ => { });

        Assert.Equal(format.Strings.ViewerSheetTruncated(5), viewer.Notice);
        viewer.SelectedSheet = 1;
        Assert.Equal(format.Strings.ViewerSheetNotRead, viewer.Notice);
        viewer.SelectedSheet = 2;
        Assert.Null(viewer.Notice);
    }

    [Fact]
    public Task UnloadingTheWorkbookPluginLeavesItsViewersOpenAndItIsCollected() => UiThread.Run(async () =>
    {
        // The workbook is plain data once opened: nothing of the plugin is left in the window.
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness, "budget.xlsx");

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.viewer.xlsx", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.False(viewer.Closed.IsCompleted);
        Assert.True(window.IsVisible);
        Collect(context);
        Assert.False(context.IsAlive, "the workbook viewer's context is still referenced by an open workbook");
        Press(window, PhysicalKey.ArrowRight);
        Render(window);
        Assert.Equal("B2", viewer.Address);
        window.Close();
    });

    [Fact]
    public Task UnloadingTheArchivesPluginLeavesAWorkbookFromAZipOpen() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        harness.Catalog.TryGetArchiveScheme("a.zip", out string? scheme);
        VfsPath inside = new VfsPath(scheme!, "/inside.xlsx") with { Container = new VfsContainer(VfsPath.Local(Path.Combine(_folder, "a.zip"))) };
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(inside);
        SheetViewerViewModel viewer = Assert.IsType<SheetViewerReady>(opening.Value).Viewer;
        var window = new SheetViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(window.IsVisible);
        opening = default;
        Collect(context);
        Assert.False(context.IsAlive, "the archives plugin's context is still referenced by a workbook read from a zip");
        window.Close();
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>
    /// A frozen header row with a fill, a number with thousands, a percentage, a boolean, a merged range; a second
    /// sheet, and a hidden third.
    /// </summary>
    private static byte[] Budget()
    {
        string budget =
            "<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>" +
            "<cols><col min=\"1\" max=\"1\" width=\"20\" customWidth=\"1\"/></cols>" +
            XlsxBytes.Data(
                "<row r=\"1\"><c r=\"A1\" t=\"s\" s=\"1\"><v>0</v></c><c r=\"B1\" t=\"s\" s=\"1\"><v>1</v></c></row>",
                "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>2</v></c><c r=\"B2\" s=\"2\"><v>1234.5</v></c></row>",
                "<row r=\"3\"><c r=\"A3\" t=\"s\"><v>3</v></c><c r=\"B3\" s=\"3\"><v>0.25</v></c><c r=\"C3\" t=\"b\"><v>1</v></c></row>",
                "<row r=\"4\"><c r=\"C4\" t=\"s\"><v>4</v></c></row>") +
            "<mergeCells count=\"1\"><mergeCell ref=\"C4:D5\"/></mergeCells>";
        string styles =
            "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.00\"/></numFmts>" +
            "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
            "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFFEB9C\"/></patternFill></fill></fills>" +
            "<borders count=\"1\"><border/></borders>" +
            "<cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" applyFont=\"1\" applyFill=\"1\"/>" +
            "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"9\" fontId=\"0\" fillId=\"0\" applyNumberFormat=\"1\"/></cellXfs>";
        return XlsxBytes.Workbook(
            [
                ("Budget", budget, null),
                ("Notes", XlsxBytes.Data("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>5</v></c></row>"), null),
                ("Secret", XlsxBytes.Data(), "hidden"),
            ],
            shared: ["Item", "Amount", "Rent", "Share", "Merged", "Read me"],
            styles: styles);
    }

    private static byte[] Long(int rows)
    {
        var data = new StringBuilder();
        for (int i = 1; i <= rows; i++)
        {
            string r = i.ToString(CultureInfo.InvariantCulture);
            data.Append("<row r=\"").Append(r).Append("\"><c r=\"A").Append(r).Append("\"><v>").Append(r)
                .Append("</v></c><c r=\"B").Append(r).Append("\" t=\"inlineStr\"><is><t>Row ").Append(r).Append("</t></is></c></row>");
        }

        return XlsxBytes.Sheet("<sheetData>" + data + "</sheetData>");
    }

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(SheetViewerWindow Window, SheetViewerViewModel Viewer)> ShowAsync(
        WindowHarness harness, string name, FlowDirection direction = FlowDirection.LeftToRight)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, name)));
        SheetViewerViewModel viewer = Assert.IsType<SheetViewerReady>(opening.Value).Viewer;
        var window = new SheetViewerWindow(viewer) { FlowDirection = direction };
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

    /// <summary>A cell's centre where the window shows it, with any mirroring around the grid applied.</summary>
    private static Point OnWindow(Avalonia.Controls.Window window, SheetGridView grid, int row, int column) =>
        grid.TranslatePoint(grid.CellBounds(row, column).Center, window)!.Value;

    /// <summary>The colour near a cell's top-start corner, inside it, clear of its text.</summary>
    private static Color Sample(Avalonia.Controls.Window window, SheetGridView grid, Rect cell)
    {
        Point at = grid.TranslatePoint(new Point(cell.X + cell.Width - 4, cell.Y + 3), window)!.Value;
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
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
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

    private static void Press(Avalonia.Controls.Window window, PhysicalKey key) => PressWith(window, key, RawInputModifiers.None);

    private static void PressWith(Avalonia.Controls.Window window, PhysicalKey key, RawInputModifiers modifiers)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
