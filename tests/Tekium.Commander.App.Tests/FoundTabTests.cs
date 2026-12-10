using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Tests.Operations;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Operations.Search;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// What a search found, in a tab of its own (docs/adr/0060): every entry under its whole path, the tab it came from
/// untouched; view, copy and delete act on the real files; Enter on a folder goes to it and Back returns; listing
/// again drops what is gone; nothing can be put into it; a saved tab comes back at the folder searched.
/// </summary>
public sealed class FoundTabTests
{
    private static async Task<(MemoryFileSystem Fs, WindowHarness Harness)> OpenAsync()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/top");
        fs.AddFile("/top/b.zip", "one");
        fs.AddDirectory("/top/v1.2");
        fs.AddFile("/top/v1.2/b.zip", "three");
        fs.AddDirectory("/top/zips");
        fs.AddDirectory("/dst");
        var harness = new WindowHarness(fs, fs.Path("/top"));
        await harness.ShowAsync();
        await harness.ViewModel.Left.Completed;
        await harness.ViewModel.Right.LoadAsync(fs.Path("/dst"));
        await harness.ViewModel.Right.Completed;
        return (fs, harness);
    }

    /// <summary>Alt+F7, a search for <paramref name="names"/>, and its button into a tab.</summary>
    private static async Task<PanelViewModel> FeedAsync(WindowHarness harness, string names)
    {
        harness.Window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });
        SearchWindow search = harness.Window.Search!;
        var vm = (SearchViewModel)search.DataContext!;
        Button feed = search.FindControl<Button>("FeedButton")!;
        Assert.False(feed.IsEffectivelyEnabled);   // nothing found yet
        vm.Names = names;
        vm.StartOrStop();
        await vm.Settled;
        await WindowHarness.Until(() => feed.IsEffectivelyEnabled);
        feed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WindowHarness.Until(() => harness.Window.Search is null && harness.ViewModel.Active.IsFound && harness.ViewModel.Active.Rows.Count > 1);
        await harness.ViewModel.Active.Completed;
        return harness.ViewModel.Active;
    }

    private static string[] Names(PanelViewModel panel) => [.. panel.Rows.Where(row => !row.IsParent).Select(row => row.Name).Order(StringComparer.Ordinal)];

    private static void Select(PanelViewModel panel, string path)
    {
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            if (!panel.Rows[i].IsParent && panel.EntryPath(panel.Rows[i].Name).Path == path)
            {
                panel.SelectedIndex = i;
                return;
            }
        }

        Assert.Fail($"no row for {path}");
    }

    [Fact]
    public Task TheButtonOpensATabWithEveryEntryUnderItsWholePath() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        PanelViewModel before = harness.ViewModel.Left;

        PanelViewModel found = await FeedAsync(harness, "*.zip");
        Snapshots.Save(harness.Window, "found-tab");

        Assert.NotSame(before, found);
        Assert.Equal(2, harness.ViewModel.LeftTabs.Tabs.Count);
        Assert.Equal(fs.Path("/top"), before.Path);   // the tab searched from keeps its place
        Assert.Equal(["mem:///top/b.zip", "mem:///top/v1.2/b.zip"], Names(found));
        Assert.Equal(found.Strings.SearchTab("*.zip"), found.TabTitle);
        Assert.Equal(fs.Path("/top"), found.Place);
        Assert.All(found.Rows.Where(row => !row.IsParent), row => Assert.Equal("zip", row.Extension));   // "v1.2" is no extension
    });

    [Fact]
    public Task EnterOnAFolderGoesToItAndBackReturnsToWhatWasFound() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        PanelViewModel found = await FeedAsync(harness, "zip*");   // the folder "zips"
        VfsPath list = found.Path;
        Select(found, "/top/zips");

        await found.OpenSelectedAsync();
        Assert.Equal(fs.Path("/top/zips"), found.Path);

        await found.BackAsync();
        Assert.Equal(list, found.Path);
        Assert.Equal(["mem:///top/zips"], Names(found));

        await found.UpAsync();   // "..": out, to the folder searched
        Assert.Equal(fs.Path("/top"), found.Path);
    });

    [Fact]
    public Task CopyMoveAndDeleteActOnTheRealFilesAndWhatIsGoneLeavesTheList() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        PanelViewModel found = await FeedAsync(harness, "*.zip");
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        Select(found, "/top/v1.2/b.zip");
        Assert.Equal(fs.Path("/top/v1.2/b.zip"), found.CursorFile());

        prompts.Targets.Enqueue("mem:///dst");
        await harness.Operations.CopyAsync(found, harness.ViewModel.Right);
        Assert.Equal("three", fs.Content("/dst/b.zip"));
        Assert.Equal(2, Names(found).Length);

        Select(found, "/top/v1.2/b.zip");
        prompts.Deletes.Enqueue(true);
        await harness.Operations.DeleteAsync(found, harness.ViewModel.Right, permanent: true);
        await found.Completed;
        Assert.False(fs.Exists("/top/v1.2/b.zip"));
        Assert.Equal(["mem:///top/b.zip"], Names(found));   // listed again: what is gone is not shown

        fs.AddDirectory("/dst/moved");
        Select(found, "/top/b.zip");
        prompts.Targets.Enqueue("mem:///dst/moved");
        await harness.Operations.MoveAsync(found, harness.ViewModel.Right);
        await found.Completed;
        Assert.Equal("one", fs.Content("/dst/moved/b.zip"));
        Assert.False(fs.Exists("/top/b.zip"));
        Assert.Empty(Names(found));
        Assert.Empty(prompts.Reports);
    });

    [Fact]
    public Task CopyingTowardsWhatWasFoundOffersTheFolderSearchedNeverTheList() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        PanelViewModel found = await FeedAsync(harness, "*.zip");
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        fs.AddFile("/dst/new.txt", "n");
        PanelViewModel right = harness.ViewModel.Right;
        await right.ReloadAsync();
        right.SelectedIndex = right.Rows.Count - 1;

        prompts.Targets.Enqueue(null);   // only what is offered matters
        await harness.Operations.CopyAsync(right, found);
        Assert.Equal(["target Copy 1 mem:///top"], prompts.Asked);

        // New folder and rename have nowhere to act: refused before asking anything.
        await harness.Operations.NewFolderAsync(found, right);
        Select(found, "/top/b.zip");
        await harness.Operations.RenameAsync(found, right);
        Assert.Equal([[found.Strings.RefuseReadOnlyHere], [found.Strings.RefuseReadOnlyHere]], prompts.Reports);
        Assert.Equal(2, Names(found).Length);
    });

    [Fact]
    public Task ASavedTabComesBackAtTheFolderSearchedAndAnotherSearchStartsThere() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        PanelViewModel found = await FeedAsync(harness, "*.zip");

        Assert.All(harness.ViewModel.LeftTabs.Saved()!.Locations, location => Assert.Equal(fs.Path("/top"), location));

        harness.Window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });
        Assert.Equal("mem:///top", ((SearchViewModel)harness.Window.Search!.DataContext!).Places);
        Assert.True(found.IsFound);
    });

    [Fact]
    public Task AListNoLongerKeptSaysNotFoundInsteadOfFailing() => UiThread.Run(async () =>
    {
        (MemoryFileSystem _, WindowHarness harness) = await OpenAsync();
        using WindowHarness owned = harness;

        await harness.ViewModel.Left.LoadAsync(new VfsPath(FoundFileSystem.SchemeName, "/999"));
        await harness.ViewModel.Left.Completed;

        Assert.True(harness.ViewModel.Left.HasProblem);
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
