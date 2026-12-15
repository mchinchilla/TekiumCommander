using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Tests.Localization;
using Tekium.Commander.App.Tests.Operations;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.FileSystem;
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
    public Task TwoFoundFilesWithTheSameNameAskBeforeOneReplacesTheOther() => UiThread.Run(async () =>
    {
        // Only a list of found files can send two "b.zip" to one folder: the second is a conflict, never a silent loss.
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        PanelViewModel found = await FeedAsync(harness, "*.zip");
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;

        Mark(found, "/top/b.zip");
        Mark(found, "/top/v1.2/b.zip");
        prompts.Targets.Enqueue("mem:///dst");
        prompts.Conflicts.Enqueue(new ConflictAnswer(ConflictAction.Skip, ForAll: false));
        await harness.Operations.CopyAsync(found, harness.ViewModel.Right);
        Assert.Equal(["target Copy 2 mem:///dst", "conflict /dst/b.zip"], prompts.Asked);
        Assert.Equal("one", fs.Content("/dst/b.zip"));

        await fs.DeleteAsync(fs.Path("/dst/b.zip"), TestContext.Current.CancellationToken);
        prompts.Asked.Clear();
        Assert.Equal(1, found.MarkedCount);   // the copied one was unmarked; the skipped one, still marked
        Mark(found, "/top/b.zip");
        prompts.Targets.Enqueue("mem:///dst");
        prompts.Conflicts.Enqueue(new ConflictAnswer(ConflictAction.Skip, ForAll: false));
        await harness.Operations.MoveAsync(found, harness.ViewModel.Right);
        await found.Completed;
        Assert.Equal(["target Move 2 mem:///dst", "conflict /dst/b.zip"], prompts.Asked);
        Assert.Equal("one", fs.Content("/dst/b.zip"));
        Assert.Equal("three", fs.Content("/top/v1.2/b.zip"));   // skipped: still where it was, and still listed
        Assert.Equal(["mem:///top/v1.2/b.zip"], Names(found));
    });

    [Fact]
    public Task EachEntryIsAskedAboutOncePerListing() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        fs.Calls.Clear();

        PanelViewModel found = await FeedAsync(harness, "*.zip");
        Assert.Single(fs.Calls, call => call == "stat /top/v1.2/b.zip");

        await found.ReloadAsync();
        await found.Completed;
        Assert.Equal(2, fs.Calls.Count(call => call == "stat /top/v1.2/b.zip"));
    });

    [Fact]
    public Task TheTabsTitleFollowsTheLanguage() => UiThread.Run(async () =>
    {
        (MemoryFileSystem _, WindowHarness harness) = await OpenAsync();
        using WindowHarness owned = harness;
        PanelViewModel found = await FeedAsync(harness, "*.zip");
        string before = found.TabTitle;

        System.Globalization.CultureInfo spanish = System.Globalization.CultureInfo.GetCultureInfo("es");
        found.Strings.Use(spanish, RepositoryCatalogs.Open().Load(spanish));

        Assert.NotEqual(before, found.TabTitle);
        Assert.Equal(found.Strings.SearchTab("*.zip"), found.TabTitle);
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

    [Fact]
    public Task EnterOnAFoundFileOfTheDiskHandsItToTheSystemAsInItsOwnFolder() => UiThread.Run(async () =>
    {
        // docs/adr/0048 decides by the entry's own path: among found files the panel's is not a place on the disk.
        string folder = Directory.CreateTempSubdirectory("tekium-found-").FullName;
        try
        {
            string file = Path.Join(folder, "v1.2", "notes.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, "n", TestContext.Current.CancellationToken);
            using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(folder));
            await harness.ShowAsync();
            await harness.ViewModel.Left.Completed;

            VfsPath list = FoundFiles.Ensure(harness.Catalog).Add(new FoundList("*.txt", VfsPath.Local(folder), [VfsPath.Local(file)]));
            await harness.ViewModel.ShowFoundAsync(list);
            PanelViewModel found = harness.ViewModel.Active;
            await found.Completed;
            Select(found, file);

            Assert.Equal(VfsPath.Local(file), found.LaunchableFile());
            Assert.Equal("txt", found.Rows[found.SelectedIndex].Extension);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public Task ATabWhoseListIsNoLongerKeptIsNotSaved() => UiThread.Run(async () =>
    {
        (MemoryFileSystem fs, WindowHarness harness) = await OpenAsync();
        using WindowHarness _ = harness;
        PanelViewModel found = await FeedAsync(harness, "*.zip");
        FoundFileSystem lists = FoundFiles.Ensure(harness.Catalog);
        for (int i = 0; i < FoundFileSystem.Kept; i++)
        {
            lists.Add(new FoundList("more", fs.Path("/top"), []));
        }

        Assert.False(found.HasPlace);
        Tekium.Commander.Core.Settings.SavedTabs saved = harness.ViewModel.LeftTabs.Saved()!;
        Assert.Equal([fs.Path("/top")], saved.Locations);   // only the tab searched from
        Assert.Equal(0, saved.Current);

        await found.ReloadAsync();
        await found.Completed;
        Assert.True(found.HasProblem);   // said as a folder that is gone, not thrown
    });

    private static void Mark(PanelViewModel panel, string path)
    {
        Select(panel, path);
        panel.ToggleMarkAndMove(0);
    }
}
