using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Operations;
using Tekium.Commander.Operations.Search;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>Compare folders, Shift+F2 (docs/adr/0063): what gets marked in each panel, and when it refuses.</summary>
public sealed class CompareFoldersTests : IDisposable
{
    private const long Second = TimeSpan.TicksPerSecond;
    private static readonly long Noon = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc).Ticks;

    private readonly MemoryFileSystem _fs = new();
    private readonly ModuleCatalog _catalog = new();
    private readonly PanelViewModel _left;
    private readonly PanelViewModel _right;
    private readonly OperationQueue _queue;
    private readonly OperationsViewModel _operations;
    private readonly ScriptedPrompts _prompts = new();

    public CompareFoldersTests()
    {
        _catalog.Load(new MemoryModule(_fs));
        RowFormat format = Formats.Invariant();
        _left = new PanelViewModel(_catalog, format);
        _right = new PanelViewModel(_catalog, format);
        _queue = new OperationQueue(_catalog, TimeProvider.System);
        _operations = new OperationsViewModel(_queue, _catalog, format.Strings) { Prompts = _prompts };
        _fs.AddDirectory("/one");
        _fs.AddDirectory("/two");
        _fs.AddDirectory("/one/sub");
        _fs.AddDirectory("/two/sub");
        _fs.AddDirectory("/one/only-left-folder");
        _fs.AddFile("/one/same.txt", "hello", Noon);
        _fs.AddFile("/two/same.txt", "hello", Noon + Second);        // within the 2-second step of FAT and zip
        _fs.AddFile("/one/newer-left.txt", "v2", Noon + 60 * Second);
        _fs.AddFile("/two/newer-left.txt", "version 1", Noon);
        _fs.AddFile("/one/newer-right.txt", "v1", Noon);
        _fs.AddFile("/two/newer-right.txt", "v2", Noon + 3600 * Second);
        _fs.AddFile("/one/resized.txt", "short", Noon);
        _fs.AddFile("/two/resized.txt", "much longer", Noon);
        _fs.AddFile("/one/only-left.txt", "x", Noon);
        _fs.AddFile("/two/only-right.txt", "y", Noon);
    }

    [Fact]
    public Task MarksWhatDiffersInBothPanels() => UiThread.Run(async () =>
    {
        await ShowAsync("/one", "/two");

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.Equal(["newer-left.txt", "only-left.txt", "resized.txt"], Marked(_left));
        Assert.Equal(["newer-right.txt", "only-right.txt", "resized.txt"], Marked(_right));
        Assert.Empty(_prompts.Reports);   // the marks are the answer
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("open ", StringComparison.Ordinal));
    });

    [Fact]
    public Task TheMarksBeforeAreReplaced() => UiThread.Run(async () =>
    {
        await ShowAsync("/one", "/two");
        Mark(_left, "same.txt");
        Mark(_right, "sub");

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.DoesNotContain("same.txt", Marked(_left));
        Assert.DoesNotContain("sub", Marked(_right));
        Assert.Equal(3, _left.MarkedCount);
        Assert.Equal(3, _right.MarkedCount);
    });

    [Fact]
    public Task TheMarkedSummaryFollowsTheNewMarksEvenWhenThereAreAsMany() => UiThread.Run(async () =>
    {
        await ShowAsync("/one", "/two");
        Mark(_left, "same.txt");
        Mark(_left, "newer-right.txt");
        Mark(_left, "sub");
        var changed = new List<string?>();
        _left.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.Equal(["newer-left.txt", "only-left.txt", "resized.txt"], Marked(_left));
        Assert.Contains(nameof(PanelViewModel.MarkedSummary), changed);
        Assert.Equal("3 selected, 8 bytes", _left.MarkedSummary);
    });

    [Fact]
    public Task WhenNothingDiffersItSaysSoAndMarksNothing() => UiThread.Run(async () =>
    {
        _fs.AddDirectory("/three");
        _fs.AddFile("/three/same.txt", "hello", Noon);
        _fs.AddFile("/three/other.txt", "hi", Noon);
        _fs.AddDirectory("/four");
        _fs.AddFile("/four/same.txt", "hello", Noon - 2 * Second);
        _fs.AddFile("/four/other.txt", "hi", Noon);
        _fs.AddDirectory("/four/a folder only here");
        await ShowAsync("/three", "/four");
        Mark(_left, "other.txt");

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.Equal(["No differences: 2 files, the same in both folders."], Assert.Single(_prompts.Reports));
        Assert.Equal(0, _left.MarkedCount);
        Assert.Equal(0, _right.MarkedCount);
    });

    [Fact]
    public Task OnlyWhatThePanelsShowIsCompared() => UiThread.Run(async () =>
    {
        await ShowAsync("/one", "/two");
        _left.FilterText = "*.md";
        await _left.Settled;

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.Empty(Marked(_left));
        Assert.Equal(["newer-left.txt", "newer-right.txt", "only-right.txt", "resized.txt", "same.txt"], Marked(_right));
    });

    [Fact]
    public Task BothPanelsOnTheSameFolderAreRefused() => UiThread.Run(async () =>
    {
        await ShowAsync("/one", "/one");
        Mark(_left, "same.txt");

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.Equal(["Both panels show the same folder."], Assert.Single(_prompts.Reports));
        Assert.Equal(["same.txt"], Marked(_left));
    });

    [Fact]
    public Task APanelThatCouldNotReadItsFolderIsRefused() => UiThread.Run(async () =>
    {
        _fs.FailOn(MemoryOp.List, "/two", MemoryFault.Denied);
        await ShowAsync("/one", "/two");
        Mark(_left, "same.txt");

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.Equal(["Both panels must show a folder read in full to compare them."], Assert.Single(_prompts.Reports));
        Assert.Equal(["same.txt"], Marked(_left));   // nothing was marked from half the picture
    });

    [Fact]
    public Task AListingCutShortIsRefused() => UiThread.Run(async () =>
    {
        // What an error kept out would look like files on the other side only, ready for F5 or F8.
        var provider = new ScriptedProvider();
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(provider));
        using var cut = new PanelViewModel(catalog, Formats.Invariant());
        provider.Answer(new Incomplete(Listings.Of(2), 5));
        await cut.LoadAsync(Listings.Here);
        await ShowAsync("/one", "/two");

        Assert.Null(PanelViewModel.CompareFolders(_left, cut));
        Assert.Null(PanelViewModel.CompareFolders(cut, _right));
        Assert.Equal(0, _left.MarkedCount);
    });

    [Fact]
    public Task TheNamesOnlyFirstLookIsRefused() => UiThread.Run(async () =>
    {
        // A large folder shows its names before sizes and dates arrive (docs/adr/0012): everything would look different.
        var provider = new ScriptedProvider();
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(provider));
        using var early = new PanelViewModel(catalog, Formats.Invariant());
        using var whole = new PanelViewModel(catalog, Formats.Invariant());
        provider.AnswerNames(new Listed(Listings.Names(PanelViewModel.ProvisionalMinimum)));
        TaskCompletionSource<ListResult> full = provider.AnswerLater();
        await early.LoadAsync(Listings.Here);
        Assert.True(early.LastLoad.Provisional);
        provider.Answer(new Listed(Listings.Of(3)));
        await whole.LoadAsync(Listings.Here);

        Assert.Null(PanelViewModel.CompareFolders(early, whole));

        full.SetResult(new Listed(Listings.Of(PanelViewModel.ProvisionalMinimum)));
        await early.Completed;
        Assert.NotNull(PanelViewModel.CompareFolders(early, whole));
    });

    [Fact]
    public Task FoundFilesAreRefused() => UiThread.Run(async () =>
    {
        await ShowAsync("/one", "/two");
        VfsPath list = FoundFiles.Ensure(_catalog).Add(new FoundList("*.txt", _fs.Path("/one"), [_fs.Path("/one/same.txt")]));
        await _left.LoadAsync(list);
        await _left.Completed;
        Assert.True(_left.IsFound);

        await _operations.CompareFoldersAsync(_left, _right);

        Assert.Equal(["Both panels must show a folder read in full to compare them."], Assert.Single(_prompts.Reports));
        Assert.Equal(0, _right.MarkedCount);
    });

    [Fact]
    public Task ShiftF2ComparesFromTheWindow() => UiThread.Run(async () =>
    {
        using var harness = new WindowHarness(_fs, _fs.Path("/one"));
        await harness.ShowAsync();
        harness.Operations.Prompts = _prompts;
        await harness.ViewModel.Right.LoadAsync(_fs.Path("/two"));
        await harness.ViewModel.Right.Completed;

        harness.Window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        harness.Window.KeyReleaseQwerty(PhysicalKey.F2, RawInputModifiers.Shift);
        await harness.Operations.Settled;

        Assert.Equal(["newer-left.txt", "only-left.txt", "resized.txt"], Marked(harness.ViewModel.Left));
        Assert.Equal(["newer-right.txt", "only-right.txt", "resized.txt"], Marked(harness.ViewModel.Right));
        Assert.Empty(_prompts.Asked);   // not a rename: F2 alone renames, Shift+F2 compares
    });

    public void Dispose()
    {
        _left.Dispose();
        _right.Dispose();
        _queue.Dispose();
    }

    private static string[] Marked(PanelViewModel panel) =>
        [.. Enumerable.Range(0, panel.Rows.Count).Select(i => panel.Rows[i]).Where(r => r.IsMarked).Select(r => r.Name)];

    private static void Mark(PanelViewModel panel, string name)
    {
        panel.SelectedIndex = Enumerable.Range(0, panel.Rows.Count).First(i => panel.Rows[i].Name == name);
        panel.ToggleMarkAndMove(0);
    }

    private async Task ShowAsync(string left, string right)
    {
        await _left.LoadAsync(_fs.Path(left));
        await _left.Completed;
        await _right.LoadAsync(_fs.Path(right));
        await _right.Completed;
    }
}
