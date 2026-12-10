using System.Globalization;
using System.Text;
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

/// <summary>Finding text in a workbook's cells, with the real workbook viewer (docs/adr/0061).</summary>
public sealed class SheetFindTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-xlsx-find-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public SheetFindTests()
    {
        var far = new StringBuilder();
        for (int i = 1; i <= 3000; i++)
        {
            string r = i.ToString(CultureInfo.InvariantCulture);
            far.Append("<row r=\"").Append(r).Append("\"><c r=\"A").Append(r).Append("\" t=\"inlineStr\"><is><t>")
                .Append(i == 2500 ? "the rent, again" : "row " + r).Append("</t></is></c></row>");
        }

        string first =
            "<cols><col min=\"3\" max=\"3\" width=\"9\" hidden=\"1\" customWidth=\"1\"/></cols>" +
            XlsxBytes.Data(
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" s=\"1\"><v>1234.5</v></c><c r=\"C1\" t=\"s\"><v>1</v></c></row>",
                "<row r=\"2\" hidden=\"1\"><c r=\"A2\" t=\"s\"><v>1</v></c></row>",
                "<row r=\"3\"><c r=\"A3\" t=\"s\"><v>2</v></c></row>");
        string styles =
            "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.00\"/></numFmts>" +
            "<fonts count=\"1\"><font><sz val=\"11\"/></font></fonts><fills count=\"1\"><fill><patternFill patternType=\"none\"/></fill></fills>" +
            "<borders count=\"1\"><border/></borders>" +
            "<cellXfs count=\"2\"><xf numFmtId=\"0\"/><xf numFmtId=\"164\" applyNumberFormat=\"1\"/></cellXfs>";
        File.WriteAllBytes(Path.Combine(_folder, "book.xlsx"), XlsxBytes.Workbook(
            [
                ("First", first, null),
                ("Far", "<sheetData>" + far + "</sheetData>", null),
                ("Secret", XlsxBytes.Data("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>2</v></c></row>"), "hidden"),
            ],
            shared: ["Rent", "hidden rent", "Rent paid"],
            styles: styles));
    }

    [Fact]
    public Task FindNextGoesCellByCellAcrossTheSheetsShown() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);
        Assert.Equal("A1", viewer.Address);

        Press(window, PhysicalKey.F7);
        window.KeyTextInput("rent");
        Press(window, PhysicalKey.Enter);

        // From the selected cell on, as a spreadsheet's Find next: A1 holds it, but it is where the search starts.
        await WindowHarness.Until(() => viewer.Found is not null);
        Assert.Equal((0, "A3"), (viewer.SelectedSheet, viewer.Address));
        Assert.Equal(viewer.Strings.ViewerFindPosition(2, 3), viewer.Find.Status);

        // On to the next sheet, far down: the tab changes and the grid scrolls to the cell.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.SelectedSheet == 1);
        Assert.Equal("A2500", viewer.Address);
        Render(window);
        SheetGridView grid = window.FindControl<SheetGridView>("Grid")!;
        Assert.True(grid.VerticalOffset > 0);
        Snapshots.Save(window, "viewer-find-xlsx");

        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.SelectedSheet == 0);
        Assert.Equal("A1", viewer.Address);
        Assert.Equal(viewer.Strings.ViewerFindPositionWrappedStart(1, 3), viewer.Find.Status);

        Press(window, PhysicalKey.Enter, RawInputModifiers.Shift);
        await WindowHarness.Until(() => viewer.SelectedSheet == 1);
        Assert.Equal(viewer.Strings.ViewerFindPositionWrappedEnd(3, 3), viewer.Find.Status);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task ANumberIsFoundAsItIsShown() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);

        viewer.Find.Text = 1234.5.ToString("#,##0.00", CultureInfo.CurrentCulture);
        await viewer.FindAsync(forward: true);
        Assert.Equal("B1", viewer.Address);

        viewer.Find.Text = "1234.5";
        await viewer.FindAsync(forward: true);
        Assert.Null(viewer.Found);
        Assert.Equal(viewer.Strings.ViewerFindNotFound, viewer.Find.Status);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task WhatIsTypedInTheBoxStaysThere() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (SheetViewerWindow window, SheetViewerViewModel viewer) = await ShowAsync(harness);

        Press(window, PhysicalKey.F, RawInputModifiers.Control);
        Press(window, PhysicalKey.ArrowDown);
        Press(window, PhysicalKey.Minus);
        window.KeyTextInput("-");
        Press(window, PhysicalKey.Tab);

        Assert.Equal("A1", viewer.Address);
        Assert.Equal(1, window.Zoom);
        Assert.Equal("-", viewer.Find.Text);

        window.Close();
        await viewer.Closed;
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

    private async Task<(SheetViewerWindow Window, SheetViewerViewModel Viewer)> ShowAsync(WindowHarness harness)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "book.xlsx")));
        SheetViewerViewModel viewer = Assert.IsType<SheetViewerReady>(opening.Value).Viewer;
        var window = new SheetViewerWindow(viewer);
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
