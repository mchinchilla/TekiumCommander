using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// Space on a folder marks it and measures it, as in Total Commander (docs/adr/0057): the size shows on its row and the
/// marked summary adds it up. Insert only marks. A size is forgotten when the folder is listed again on purpose.
/// </summary>
public sealed class FolderSizeTests : IDisposable
{
    private readonly MemoryFileSystem _fs = new();
    private readonly RowFormat _format = Formats.Invariant();
    private readonly PanelViewModel _panel;

    public FolderSizeTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new MemoryModule(_fs));
        _panel = new PanelViewModel(catalog, _format);
        _fs.AddDirectory("/home");
        _fs.AddDirectory("/home/photos");
        _fs.AddFile("/home/photos/a.jpg", new string('a', 600));
        _fs.AddDirectory("/home/photos/2025");
        _fs.AddFile("/home/photos/2025/b.jpg", new string('b', 400));
        _fs.AddDirectory("/home/music");
        _fs.AddFile("/home/music/song.flac", new string('s', 2000));
        _fs.AddFile("/home/notes.txt", new string('n', 30));
    }

    [Fact]
    public Task SpaceOnAFolderMarksItAndShowsItsSizeThere() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select("photos");

        _panel.MarkAndMeasure();
        await _panel.Measured;

        Assert.True(Row("photos").IsMarked);
        Assert.Equal(_format.Size(1000), Row("photos").SizeText);
        Assert.Equal(_panel.Strings.StatusMarkedSize(1, _format.Size(1000)), _panel.MarkedSummary);
        Assert.Equal(string.Empty, Row("music").SizeText);   // only the folder asked for
    });

    [Fact]
    public Task SpaceAgainUnmarksKeepsTheSizeAndDoesNotMeasureTwice() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select("photos");
        _panel.MarkAndMeasure();
        await _panel.Measured;

        _panel.MarkAndMeasure();
        await _panel.Measured;

        Assert.False(Row("photos").IsMarked);
        Assert.Equal(_format.Size(1000), Row("photos").SizeText);
        Assert.Single(_fs.Calls, call => call == "list /home/photos");
    });

    [Fact]
    public Task InsertOnlyMarksAndTheSummaryWaitsForEveryFolderSize() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select("music");
        _panel.ToggleMarkAndMove(0);   // Insert, Shift+arrows
        Select("notes.txt");
        _panel.ToggleMarkAndMove(0);

        Assert.Equal(string.Empty, Row("music").SizeText);
        Assert.DoesNotContain("list /home/music", _fs.Calls);
        Assert.Equal(_panel.Strings.StatusMarked(2), _panel.MarkedSummary);   // a sum without music would mislead

        Select("music");
        _panel.MarkAndMeasure();   // unmarks it, measures it
        _panel.MarkAndMeasure();   // marks it again
        await _panel.Measured;

        Assert.Equal(_panel.Strings.StatusMarkedSize(2, _format.Size(2030)), _panel.MarkedSummary);
    });

    [Fact]
    public Task AFolderWithAnUnreadablePartShowsALowerBound() => UiThread.Run(async () =>
    {
        _fs.FailOn(MemoryOp.List, "/home/photos/2025", MemoryFault.Denied);
        await ShowAsync();
        Select("photos");

        _panel.MarkAndMeasure();
        await _panel.Measured;

        Assert.Equal(_panel.Strings.SizeAtLeast(_format.Size(600)), Row("photos").SizeText);
    });

    [Fact]
    public Task ListingAgainOrGoingElsewhereForgetsTheSizes() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select("photos");
        _panel.MarkAndMeasure();
        await _panel.Measured;

        await _panel.ReloadAsync();   // Ctrl/⌘+R, or an operation that ended
        await _panel.Completed;
        Assert.Equal(string.Empty, Row("photos").SizeText);
        Assert.True(Row("photos").IsMarked);   // marks stay, as always
        Assert.Equal(_panel.Strings.StatusMarked(1), _panel.MarkedSummary);

        _panel.MarkAndMeasure();   // unmarks, measures again
        await _panel.Measured;
        await _panel.LoadAsync(_fs.Path("/home/photos"));
        await _panel.Completed;
        await _panel.LoadAsync(_fs.Path("/home"));
        await _panel.Completed;
        Assert.Equal(string.Empty, Row("photos").SizeText);
    });

    [Fact]
    public Task AMeasurementThatEndsAfterThePanelLeftShowsNothing() => UiThread.Run(async () =>
    {
        await ShowAsync();
        var gate = new TaskCompletionSource();
        _fs.BeforeCall = call =>
        {
            if (call == "list /home/photos/2025")
            {
                gate.Task.Wait(TestContext.Current.CancellationToken);
            }
        };
        Select("photos");
        _panel.MarkAndMeasure();

        _fs.BeforeCall = null;
        Task leaving = _panel.LoadAsync(_fs.Path("/home/music"));
        gate.SetResult();
        await leaving;
        await _panel.Completed;
        await _panel.Measured;
        await _panel.LoadAsync(_fs.Path("/home"));
        await _panel.Completed;

        Assert.Equal(string.Empty, Row("photos").SizeText);
    });

    [Fact]
    public Task MeasuringAllGivesEveryFolderItsSizeOnceWithoutMarkingAnything() => UiThread.Run(async () =>
    {
        _fs.AddLink("/home/elsewhere", toDirectory: true, target: "/home/music");
        await ShowAsync();
        Select("photos");
        _panel.MarkAndMeasure();   // measured already: not walked again
        await _panel.Measured;

        _panel.MeasureAllFolders();
        await _panel.Measured;

        Assert.Equal(_format.Size(1000), Row("photos").SizeText);
        Assert.Equal(_format.Size(2000), Row("music").SizeText);
        Assert.Equal(string.Empty, Row("elsewhere").SizeText);   // a link: its content is somewhere else
        Assert.Single(_fs.Calls, call => call == "list /home/photos");
        Assert.Single(_fs.Calls, call => call == "list /home/music");
        Assert.Equal(1, _panel.MarkedCount);   // only what Space marked
        Assert.Equal(_panel.Strings.StatusMarkedSize(1, _format.Size(1000)), _panel.MarkedSummary);
    });

    [Fact]
    public Task MeasuringAllStopsWhenThePanelLeaves() => UiThread.Run(async () =>
    {
        await ShowAsync();
        var gate = new TaskCompletionSource();
        var walking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fs.BeforeCall = call =>
        {
            if (call == "list /home/music")
            {
                walking.TrySetResult();
                gate.Task.Wait(TestContext.Current.CancellationToken);
            }
        };

        _panel.MeasureAllFolders();   // music first, in name order
        await walking.Task;           // held inside music, so photos is still to come when the panel leaves
        Task leaving = _panel.LoadAsync(_fs.Path("/home/photos/2025"));
        gate.SetResult();
        await leaving;
        await _panel.Completed;
        await _panel.Measured;

        Assert.DoesNotContain("list /home/photos", _fs.Calls);   // the next folder was never walked
    });

    [Fact]
    public Task TheSpaceKeyInTheWindowMeasures() => UiThread.Run(async () =>
    {
        using var harness = new WindowHarness(_fs, _fs.Path("/home"));
        await harness.ShowAsync();
        PanelViewModel left = harness.ViewModel.Left;
        await left.Completed;
        left.SelectedIndex = IndexOf(left, "photos");

        harness.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await left.Measured;
        Dispatcher.UIThread.RunJobs();
        Snapshots.Save(harness.Window, "folder-size");

        FileRow photos = left.Rows[IndexOf(left, "photos")];
        Assert.True(photos.IsMarked);
        Assert.Equal(harness.ViewModel.Format.Size(1000), photos.SizeText);

        // Alt+Shift+Enter (Option+Shift+Enter on a Mac keyboard): the rest.
        harness.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Alt | RawInputModifiers.Shift);
        await left.Measured;
        Dispatcher.UIThread.RunJobs();
        Snapshots.Save(harness.Window, "folder-size-all");
        Assert.Equal(harness.ViewModel.Format.Size(2000), left.Rows[IndexOf(left, "music")].SizeText);
        Assert.Equal(1, left.MarkedCount);
    });

    public void Dispose() => _panel.Dispose();

    private async Task ShowAsync()
    {
        await _panel.LoadAsync(_fs.Path("/home"));
        await _panel.Completed;
    }

    private static int IndexOf(PanelViewModel panel, string name)
    {
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            if (panel.Rows[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    private void Select(string name) => _panel.SelectedIndex = IndexOf(_panel, name);

    private FileRow Row(string name) => _panel.Rows[IndexOf(_panel, name)];
}
