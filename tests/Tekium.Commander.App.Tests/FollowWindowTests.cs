using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Tests.Operations;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>The real window following changes made outside the app, over the local disk (docs/adr/0054).</summary>
public sealed class FollowWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-follow-").FullName;
    private readonly CountingProvider _provider = new(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()));

    private VfsPath Folder => VfsPath.Local(_folder);

    [Fact]
    public Task AListingNobodyAskedForLeavesTheViewAndTheCursorAlone() => UiThread.Run(async () =>
    {
        for (int i = 0; i < 300; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(_folder, $"file-{i:D3}.txt"), "x", TestContext.Current.CancellationToken);
        }

        using var harness = new WindowHarness(_provider, Folder);
        await harness.ShowAsync();
        await SettleAsync(harness, () => _provider.Listings);
        ScrollViewer scroller = Scroller(harness);
        harness.ViewModel.Left.SelectedIndex = 5;
        scroller.Offset = new Vector(0, 2000);
        await WindowHarness.Until(() => scroller.Offset.Y > 1000);
        double scrolled = scroller.Offset.Y;

        await File.WriteAllTextAsync(Path.Combine(_folder, "zzz-new.txt"), "x", TestContext.Current.CancellationToken);
        await WindowHarness.Until(() => harness.ViewModel.Left.Rows.Count == 302);
        await SettleAsync(harness, () => _provider.Listings);

        Assert.Equal("file-004.txt", harness.ViewModel.Left.Rows[harness.ViewModel.Left.SelectedIndex].Name);
        Assert.Equal(scrolled, scroller.Offset.Y, 0.5);

        // The keyboard still drives the cursor, and the view goes back to it.
        harness.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        harness.Window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await WindowHarness.Until(() => harness.ViewModel.Left.Rows[harness.ViewModel.Left.SelectedIndex].Name == "file-005.txt");
        await WindowHarness.Until(() => scroller.Offset.Y < scrolled);
    });

    [Fact]
    public Task AnOperationOfTheAppHoldsEveryWatchWhileItRuns() => UiThread.Run(async () =>
    {
        // Writable, unlike the counting provider: the listings are counted as the rows each panel shows.
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), Folder);
        await harness.ShowAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;   // after the window opens: it sets its own
        int shown = 0;
        harness.ViewModel.Left.PropertyChanged += (_, e) => shown += e.PropertyName == nameof(PanelViewModel.Rows) ? 1 : 0;
        harness.ViewModel.Right.PropertyChanged += (_, e) => shown += e.PropertyName == nameof(PanelViewModel.Rows) ? 1 : 0;
        var watchingWhileBusy = new List<bool>();
        harness.Operations.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OperationsViewModel.IsBusy) && harness.Operations.IsBusy)
            {
                watchingWhileBusy.Add(harness.ViewModel.Left.IsWatching || harness.ViewModel.Right.IsWatching);
            }
        };
        await SettleAsync(harness, () => shown);
        Assert.True(harness.ViewModel.Left.IsWatching && harness.ViewModel.Right.IsWatching);
        int before = shown;

        prompts.FolderNames.Enqueue("made");
        await harness.ViewModel.NewFolder();
        await harness.Operations.Settled;
        await SettleAsync(harness, () => shown);

        Assert.True(Directory.Exists(Path.Combine(_folder, "made")), string.Join(" | ", prompts.Asked));
        Assert.Equal([false], watchingWhileBusy);
        Assert.True(harness.ViewModel.Left.IsWatching && harness.ViewModel.Right.IsWatching);

        // The operation's own listing of each panel, and on macOS sometimes one more each: FSEvents may hand the new
        // watch the operation's last change, made a few ms before it started (docs/adr/0054). Without the hold, 4 always.
        Assert.InRange(shown - before, 2, 4);
    });

    [Fact]
    public Task AQuestionOpenKeepsThePanelWhereTheQuestionIsAbout() => UiThread.Run(async () =>
    {
        string work = Directory.CreateDirectory(Path.Combine(_folder, "work")).FullName;
        await File.WriteAllTextAsync(Path.Combine(work, "a.txt"), "x", TestContext.Current.CancellationToken);
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(work));
        await harness.ShowAsync();
        PanelViewModel left = harness.ViewModel.Left;
        left.SelectedIndex = 1;   // a.txt
        await WindowHarness.Until(() => left.IsWatching);

        // Shift+F6 opens the real question; the folder goes away while it is open.
        Task rename = harness.ViewModel.Rename();
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<DialogWindow>().Any(dialog => dialog.IsVisible));
        Assert.False(left.IsWatching || harness.ViewModel.Right.IsWatching);
        Directory.Delete(work, recursive: true);
        await Task.Delay(TimeSpan.FromMilliseconds(600), TestContext.Current.CancellationToken);
        Assert.Equal(VfsPath.Local(work), left.Path);

        // Answered (Esc): the panel finds out and goes up.
        DialogWindow open = harness.Window.OwnedWindows.OfType<DialogWindow>().First(dialog => dialog.IsVisible);
        open.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await rename;
        await WindowHarness.Until(() => left.Path == Folder && left.State.Value is PanelReady);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static ScrollViewer Scroller(WindowHarness harness) =>
        harness.Window.FindControl<FilePanel>("LeftPanel")!.FindControl<ListBox>("RowsList")!.GetVisualDescendants().OfType<ScrollViewer>().First();

    /// <summary>Until <paramref name="count"/> has not moved for a while: what FSEvents replays when a watch starts is behind.</summary>
    private static async Task SettleAsync(WindowHarness harness, Func<int> count)
    {
        int seen;
        do
        {
            seen = count();
            await Task.Delay(TimeSpan.FromMilliseconds(700), TestContext.Current.CancellationToken);
            await WindowHarness.Until(() => harness.ViewModel.Left.Followed.IsCompleted && harness.ViewModel.Right.Followed.IsCompleted);
        }
        while (count() != seen);
    }
}
