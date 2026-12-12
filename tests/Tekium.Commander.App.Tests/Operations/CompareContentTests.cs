using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Operations;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>Compare by content from the view model (docs/adr/0062): which two files, and what the dialog says.</summary>
public sealed class CompareContentTests : IDisposable
{
    private readonly MemoryFileSystem _fs = new();
    private readonly PanelViewModel _left;
    private readonly PanelViewModel _right;
    private readonly OperationQueue _queue;
    private readonly OperationsViewModel _operations;
    private readonly ScriptedPrompts _prompts = new();

    public CompareContentTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new MemoryModule(_fs));
        RowFormat format = Formats.Invariant();
        _left = new PanelViewModel(catalog, format);
        _right = new PanelViewModel(catalog, format);
        _queue = new OperationQueue(catalog, TimeProvider.System);
        _operations = new OperationsViewModel(_queue, catalog, format.Strings) { Prompts = _prompts };
        _fs.AddDirectory("/one");
        _fs.AddDirectory("/two");
        _fs.AddFile("/one/a.txt", "hello");
        _fs.AddFile("/one/b.txt", "jello");
        _fs.AddFile("/one/c.txt", "hello, world");
        _fs.AddFile("/two/a.txt", "hello");
        _fs.AddFile("/two/z.txt", "help!");
    }

    [Fact]
    public Task TwoFilesMarkedInOnePanelAreComparedWithEachOther() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");

        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal(["mem:///one/a.txt", "mem:///one/b.txt", "The files differ from offset 0 (0x0)."], Assert.Single(_prompts.CompareResults));
        Assert.Equal(2, _left.MarkedCount);   // the marks are what was compared: they stay for what comes next
    });

    [Fact]
    public Task TheFileUnderTheCursorIsComparedWithItsNamesakeInTheOtherPanel() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        Select(_right, "z.txt");   // the cursor elsewhere: the same name wins

        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal(["mem:///one/a.txt", "mem:///two/a.txt", "The files are identical: 5 bytes each."], Assert.Single(_prompts.CompareResults));
    });

    [Fact]
    public Task WithoutANamesakeTheOtherPanelsCursorFileIsTaken() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "b.txt");
        Select(_right, "z.txt");

        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal(["mem:///one/b.txt", "mem:///two/z.txt", "The files differ from offset 0 (0x0)."], Assert.Single(_prompts.CompareResults));
    });

    [Fact]
    public Task OneFileMarkedInEachPanelAreTheTwo() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_right, "z.txt");

        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal(["mem:///one/a.txt", "mem:///two/z.txt", "The files differ from offset 3 (0x3)."], Assert.Single(_prompts.CompareResults));
    });

    [Fact]
    public Task FilesOfDifferentSizesSayBothSizes() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "c.txt");

        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal("The files differ in size: 5 bytes and 12 bytes.", Assert.Single(_prompts.CompareResults)[2]);
    });

    [Fact]
    public Task WithoutTwoFilesItSaysHowToPickThem() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        Mark(_left, "c.txt");

        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal(["Mark two files in one panel, or have a file under the cursor in each panel."], Assert.Single(_prompts.Reports));
        Assert.Empty(_prompts.CompareResults);
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("open ", StringComparison.Ordinal));
    });

    [Fact]
    public Task AFileThatCannotBeReadIsReportedAndNothingIsSaidAboutTheContent() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _fs.FailOn(MemoryOp.OpenRead, "/two/a.txt", MemoryFault.Denied);

        await _operations.CompareContentAsync(_left, _right);

        Assert.Empty(_prompts.CompareResults);
        Assert.Equal(["1 item failed:", "mem:///two/a.txt: Permission denied."], Assert.Single(_prompts.Reports));   // which of the two
    });

    [Fact]
    public Task WithBothPanelsInOneFolderTheFileItselfIsNotItsNamesake() => UiThread.Run(async () =>
    {
        await _left.LoadAsync(_fs.Path("/one"));
        await _left.Completed;
        await _right.LoadAsync(_fs.Path("/one"));
        await _right.Completed;
        Select(_left, "a.txt");
        Select(_right, "b.txt");

        await _operations.CompareContentAsync(_left, _right);
        Select(_right, "a.txt");
        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal(["mem:///one/a.txt", "mem:///one/b.txt", "The files differ from offset 0 (0x0)."], Assert.Single(_prompts.CompareResults));
        Assert.Equal(["Mark two files in one panel, or have a file under the cursor in each panel."], Assert.Single(_prompts.Reports));
    });

    [Fact]
    public Task ComparingLeavesTheLastOperationUndoable() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "b.txt");
        _prompts.Targets.Enqueue("/two");
        await _operations.CopyAsync(_left, _right);
        Select(_left, "a.txt");

        await _operations.CompareContentAsync(_left, _right);

        Assert.Single(_prompts.CompareResults);
        Assert.True(_operations.CanUndo);   // it changed nothing, so the copy is still what undo reverses
    });

    [Fact]
    public Task FilesThatDifferGoToTheDiffWhenItOpens() => UiThread.Run(async () =>
    {
        // docs/adr/0064: the lines show more than the first byte that differs; no dialog besides.
        await ShowAsync();
        var asked = new List<(string, string)>();
        _operations.OpenDiff = (left, right) =>
        {
            asked.Add((left.Path, right.Path));
            return Task.FromResult(true);
        };
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");

        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal([("/one/a.txt", "/one/b.txt")], asked);
        Assert.Empty(_prompts.CompareResults);
    });

    [Fact]
    public Task WhenTheDiffDoesNotOpenOrTheFilesAreTheSameTheDialogSaysIt() => UiThread.Run(async () =>
    {
        await ShowAsync();
        int asked = 0;
        _operations.OpenDiff = (_, _) =>
        {
            asked++;
            return Task.FromResult(false);   // not text
        };
        Select(_left, "a.txt");   // its namesake in the other panel: the same bytes

        await _operations.CompareContentAsync(_left, _right);
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        await _operations.CompareContentAsync(_left, _right);

        Assert.Equal(1, asked);   // only for the pair that differs
        Assert.Equal(2, _prompts.CompareResults.Count);
        Assert.Equal("The files differ from offset 0 (0x0).", _prompts.CompareResults[1][2]);
    });

    [Fact]
    public Task CtrlShiftDComparesFromTheWindow() => UiThread.Run(async () =>
    {
        using var harness = new WindowHarness(_fs, _fs.Path("/one"));
        await harness.ShowAsync();
        harness.Operations.Prompts = _prompts;
        Mark(harness.ViewModel.Left, "a.txt");
        Mark(harness.ViewModel.Left, "c.txt");

        harness.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        harness.Window.KeyReleaseQwerty(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        await harness.Operations.Settled;

        Assert.Equal("The files differ in size: 5 bytes and 12 bytes.", Assert.Single(_prompts.CompareResults)[2]);
    });

    /// <summary>The real dialog, with paths long enough to wrap: saved as a PNG when TEKIUM_SNAPSHOT_DIR is set.</summary>
    [Fact]
    public Task TheAnswerShowsInItsDialog() => UiThread.Run(async () =>
    {
        const string deep = "/one/a folder with a rather long name/and another one inside it/and one more for good measure";
        _fs.AddDirectory("/one/a folder with a rather long name");
        _fs.AddDirectory("/one/a folder with a rather long name/and another one inside it");
        _fs.AddDirectory(deep);
        _fs.AddFile(deep + "/quarterly report, final version.txt", "hello");
        _fs.AddFile(deep + "/quarterly report, final version (copy).txt", "hellO");
        using var harness = new WindowHarness(_fs, _fs.Path(deep));
        await harness.ShowAsync();
        Mark(harness.ViewModel.Left, "quarterly report, final version.txt");
        Mark(harness.ViewModel.Left, "quarterly report, final version (copy).txt");

        harness.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.OwnedWindows.Count == 1 && harness.Window.OwnedWindows[0].IsVisible);
        var dialog = Assert.IsType<DialogWindow>(harness.Window.OwnedWindows[0]);
        await WindowHarness.Until(() => true);
        Snapshots.Save(dialog, "dialog-compare-content");
        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.OwnedWindows.Count == 0);
        await harness.Operations.Settled;
    });

    public void Dispose()
    {
        _left.Dispose();
        _right.Dispose();
        _queue.Dispose();
    }

    private static string[] Names(PanelViewModel panel) => [.. Enumerable.Range(0, panel.Rows.Count).Select(i => panel.Rows[i].Name)];

    private static void Select(PanelViewModel panel, string name) =>
        panel.SelectedIndex = Array.IndexOf(Names(panel), name);

    private static void Mark(PanelViewModel panel, string name)
    {
        Select(panel, name);
        panel.ToggleMarkAndMove(0);
    }

    private async Task ShowAsync()
    {
        await _left.LoadAsync(_fs.Path("/one"));
        await _left.Completed;
        await _right.LoadAsync(_fs.Path("/two"));
        await _right.Completed;
    }
}
