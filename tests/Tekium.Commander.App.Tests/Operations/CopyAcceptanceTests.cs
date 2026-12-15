using Tekium.Commander.Operations;
using Tekium.Commander.App.Operations;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.App.Views;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>
/// M3's acceptance on the real window: a bulk copy with conflicts, driven only by keys and dialogs, loses no file
/// (PLAN.md §3).
/// </summary>
public sealed class CopyAcceptanceTests
{
    private static readonly long Older = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    private static readonly long Newer = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    [Fact]
    public Task MarkF5AndOverwriteOlderForAllLosesNothing() => UiThread.Run(async () =>
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/src");
        fs.AddDirectory("/dst");
        fs.AddFile("/src/a.txt", "new a", Newer);   // newer than the target's: overwritten
        fs.AddFile("/src/b.txt", "old b", Older);   // older than the target's: kept
        fs.AddFile("/src/c.txt", "c", Older);       // no conflict: copied
        fs.AddFile("/dst/a.txt", "old a", Older);
        fs.AddFile("/dst/b.txt", "new b", Newer);
        fs.AddFile("/dst/keep.txt", "keep", Older);

        using var harness = new WindowHarness(fs, fs.Path("/src"));
        await harness.ShowAsync();
        await harness.ViewModel.Right.LoadAsync(fs.Path("/dst"));
        await harness.ViewModel.Right.Completed;

        Press(harness.Window, PhysicalKey.ArrowDown);   // a.txt
        Press(harness.Window, PhysicalKey.Insert);
        Press(harness.Window, PhysicalKey.Insert);
        Press(harness.Window, PhysicalKey.Insert);
        Assert.Equal(3, harness.ViewModel.Left.MarkedCount);

        Press(harness.Window, PhysicalKey.F5);
        DialogWindow target = await DialogAsync(harness.Window);
        Assert.Equal("mem:///dst", target.FindControl<TextBox>("InputBox")!.Text);   // another file system shows its scheme (docs/adr/0022)
        Press(target, PhysicalKey.Enter);

        DialogWindow conflict = await DialogAsync(harness.Window);
        Assert.Equal("Already exists", conflict.Title);
        Assert.True(harness.Window.FindControl<Border>("ProgressStrip")!.IsVisible);
        // Nothing copied yet (the first entry waits on this question): the bar draws nothing.
        ProgressBar bar = harness.Window.FindControl<ProgressBar>("ProgressBar")!;
        Assert.True(bar.IsEffectivelyVisible);
        Assert.Equal(0, bar.Value);
        Assert.DoesNotContain(bar.GetVisualDescendants().OfType<Border>(), b => b.Name == "PART_Indicator" && b.IsEffectivelyVisible && b.Bounds.Width > 1);
        Snapshots.Save(harness.Window, "m3-copy-progress");
        Snapshots.Save(conflict, "m3-conflict-dialog");

        // A large file of a large copy, seconds in (docs/adr/0014): the thin bar under the total shows that file. The
        // operation is held by the question, so this report is the last one drawn until it is answered.
        const long MB = 1_000_000;
        var observer = new UiObserver(harness.Operations, "Copying");
        for (int tenth = 0; tenth <= 50; tenth++)
        {
            harness.Operations.Show(observer, new OperationProgress(
                5, 15, 3_000 * MB + tenth * 4 * MB, 9_700 * MB, fs.Path("/src/rch6.zip"), Scanning: false,
                600 * MB, 1_400 * MB, TimeSpan.FromSeconds(tenth / 10.0)));
        }

        harness.Window.UpdateLayout();
        ProgressBar fileBar = harness.Window.FindControl<ProgressBar>("FileProgressBar")!;
        Assert.True(fileBar.IsEffectivelyVisible);
        Assert.Equal(3, fileBar.Bounds.Height);
        Assert.True(fileBar.Bounds.Width > 100);
        Snapshots.Save(harness.Window, "m3-copy-progress-file");
        conflict.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
        conflict.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Overwrite if older").Command!.Execute(null);

        await WindowHarness.Until(() => !harness.Operations.IsBusy);
        await harness.Operations.Settled;

        Assert.Equal("new a", fs.Content("/dst/a.txt"));
        Assert.Equal("new b", fs.Content("/dst/b.txt"));
        Assert.Equal("c", fs.Content("/dst/c.txt"));
        Assert.Equal("keep", fs.Content("/dst/keep.txt"));
        Assert.Equal("new a", fs.Content("/src/a.txt"));
        Assert.Equal("old b", fs.Content("/src/b.txt"));
        Assert.Equal("c", fs.Content("/src/c.txt"));
        Assert.Empty(harness.Window.OwnedWindows);   // nothing failed: no report
        Assert.False(harness.Window.FindControl<Border>("ProgressStrip")!.IsVisible);
        // Copied, unmarked; b.txt, left alone because the target is newer, stays marked.
        Assert.Equal(1, harness.ViewModel.Left.MarkedCount);
        Assert.True(harness.ViewModel.Left.Rows.Single(r => r.Name == "b.txt").IsMarked);
        Assert.Contains(harness.ViewModel.Right.Rows, r => r.Name == "c.txt");

        // Undo removes what the copy created; the overwrite was not kept, so the report says it stays.
        Press(harness.Window, PhysicalKey.Z, RawInputModifiers.Control);
        DialogWindow report = await DialogAsync(harness.Window);
        string[] lines = [.. report.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];
        Assert.Contains("1 change cannot be undone:", lines);
        Assert.Contains("mem:///dst/a.txt: It overwrote a file that was not kept.", lines);
        Press(report, PhysicalKey.Enter);
        await harness.Operations.Settled;

        Assert.False(fs.Exists("/dst/c.txt"));
        Assert.Equal("new a", fs.Content("/dst/a.txt"));
        Assert.Equal("new b", fs.Content("/dst/b.txt"));
        Assert.Equal("c", fs.Content("/src/c.txt"));
    });

    [Fact]
    public Task ClosingWhileCopyingAsksDefaultsToStayingAndOnlyClosesOnceStopped() => UiThread.Run(async () =>
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/src");
        fs.AddDirectory("/dst");
        fs.AddFile("/src/a.txt", "a");
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        fs.BeforeCall = call =>
        {
            if (call.StartsWith("open /src/a.txt", StringComparison.Ordinal))
            {
                reading.Set();
                release.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            }
        };

        using var harness = new WindowHarness(fs, fs.Path("/src"));
        await harness.ShowAsync();
        await harness.ViewModel.Right.LoadAsync(fs.Path("/dst"));
        await harness.ViewModel.Right.Completed;
        Press(harness.Window, PhysicalKey.ArrowDown);
        Press(harness.Window, PhysicalKey.F5);
        Press(await DialogAsync(harness.Window), PhysicalKey.Enter);
        await WindowHarness.Until(() => reading.IsSet);

        harness.Window.Close();
        DialogWindow quit = await DialogAsync(harness.Window);
        Assert.Equal("Operation in progress", quit.Title);
        harness.Window.Close();   // asked again while asking: still one dialog
        Dispatcher.UIThread.RunJobs();
        Assert.Single(harness.Window.OwnedWindows);
        Press(quit, PhysicalKey.Enter);   // the default keeps the operation
        await WindowHarness.Until(() => harness.Window.OwnedWindows.Count == 0);
        Assert.True(harness.Window.IsVisible);

        harness.Window.Close();
        quit = await DialogAsync(harness.Window);
        quit.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Cancel and quit").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(harness.Window.IsVisible);   // still writing: waits for the entry in hand to be cleaned up

        release.Set();
        await WindowHarness.Until(() => !harness.Window.IsVisible);
        Assert.False(fs.Exists("/dst/a.txt"));
    });

    private static async Task<DialogWindow> DialogAsync(Window owner)
    {
        await WindowHarness.Until(() => owner.OwnedWindows.Count == 1 && owner.OwnedWindows[0].IsVisible);
        return Assert.IsType<DialogWindow>(owner.OwnedWindows[0]);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        if (window.IsVisible)
        {
            window.KeyReleaseQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
