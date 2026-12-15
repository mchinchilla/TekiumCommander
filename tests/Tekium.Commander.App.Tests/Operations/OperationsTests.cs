using Avalonia.Threading;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.Operations;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>F5–F8 and undo from the view model, against scripted prompts and the in-memory file system (docs/adr/0014).</summary>
public sealed class OperationsTests : IDisposable
{
    private readonly MemoryFileSystem _fs = new();
    private readonly PanelViewModel _left;
    private readonly PanelViewModel _right;
    private readonly OperationQueue _queue;
    private readonly OperationsViewModel _operations;
    private readonly ScriptedPrompts _prompts = new();

    public OperationsTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new MemoryModule(_fs));
        RowFormat format = Formats.Invariant();
        _left = new PanelViewModel(catalog, format);
        _right = new PanelViewModel(catalog, format);
        _queue = new OperationQueue(catalog, TimeProvider.System);
        _operations = new OperationsViewModel(_queue, catalog, format.Strings) { Prompts = _prompts };
        _fs.AddDirectory("/src");
        _fs.AddDirectory("/dst");
        _fs.AddFile("/src/a.txt", "a");
        _fs.AddFile("/src/b.txt", "b");
        _fs.AddFile("/src/c.txt", "c");
    }

    [Fact]
    public Task CopyOffersTheOtherPanelCopiesTheMarkedEntriesAndReloadsBothPanels() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "c.txt");
        _prompts.Targets.Enqueue("/dst");

        await _operations.CopyAsync(_left, _right);

        Assert.Equal(["target Copy 2 mem:///dst"], _prompts.Asked);
        Assert.Equal("a", _fs.Content("/dst/a.txt"));
        Assert.Equal("c", _fs.Content("/dst/c.txt"));
        Assert.False(_fs.Exists("/dst/b.txt"));
        Assert.Equal(["..", "a.txt", "c.txt"], Names(_right));
        Assert.Equal(0, _left.MarkedCount);
        Assert.Empty(_prompts.Reports);
        Assert.True(_operations.CanUndo);
        Assert.False(_operations.IsBusy);
    });

    [Fact]
    public Task EachEntryIsUnmarkedOnceCopiedNotWhenTheWholeCopyEnds() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        _prompts.Targets.Enqueue("/dst");
        var stalled = new TaskCompletionSource();
        using var resume = new ManualResetEventSlim();
        _fs.BeforeCall = call =>
        {
            if (call == "open /src/b.txt")
            {
                stalled.TrySetResult();
                resume.Wait(TestContext.Current.CancellationToken);   // on the pool: the engine's thread, not the UI's
            }
        };

        Task copy = _operations.CopyAsync(_left, _right);
        await stalled.Task.WaitAsync(TestContext.Current.CancellationToken);
        await WindowHarness.Until(() => _left.MarkedCount == 1);   // a.txt is done; b.txt is still being copied

        Assert.False(_left.Rows[Array.IndexOf(Names(_left), "a.txt")].IsMarked);
        Assert.True(_left.Rows[Array.IndexOf(Names(_left), "b.txt")].IsMarked);
        resume.Set();
        await copy;
        Assert.Equal(0, _left.MarkedCount);
    });

    [Fact]
    public Task WhatFailsStaysMarkedAndWhatWasCopiedDoesNot() => UiThread.Run(async () =>
    {
        _fs.FailOn(MemoryOp.OpenRead, "/src/b.txt", MemoryFault.Denied);
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        Mark(_left, "c.txt");
        _prompts.Targets.Enqueue("/dst");

        await _operations.CopyAsync(_left, _right);

        Assert.Equal(1, _left.MarkedCount);
        Assert.True(_left.Rows[Array.IndexOf(Names(_left), "b.txt")].IsMarked);
        Assert.False(_left.Rows[Array.IndexOf(Names(_left), "a.txt")].IsMarked);
    });

    [Fact]
    public Task WithoutMarksTheCursorRowIsCopied() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "b.txt");
        _prompts.Targets.Enqueue("/dst");

        await _operations.CopyAsync(_left, _right);

        Assert.Equal("b", _fs.Content("/dst/b.txt"));
        Assert.False(_fs.Exists("/dst/a.txt"));
        Assert.False(_fs.Exists("/dst/c.txt"));
    });

    [Fact]
    public Task ATargetThatIsNotAFolderIsAskedAgainWithTheReason() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Targets.Enqueue("/nowhere ");
        _prompts.Targets.Enqueue("/src/b.txt");
        _prompts.Targets.Enqueue(null);

        await _operations.CopyAsync(_left, _right);

        Assert.Equal(
            ["target Copy 1 mem:///dst", "target Copy 1 mem:///dst “/nowhere” is not an existing folder.", "target Copy 1 mem:///dst “/src/b.txt” is not an existing folder."],
            _prompts.Asked);
        Assert.False(_operations.CanUndo);
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("open ", StringComparison.Ordinal));
    });

    [Fact]
    public Task ATargetOutOfReachOrARefusedAddressIsAskedAgainWithTheReason() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _fs.AddDirectory("/gone");
        _fs.FailOn(MemoryOp.Stat, "/gone", MemoryFault.Unavailable);
        _prompts.Targets.Enqueue("/gone");
        _prompts.Targets.Enqueue("sftp://ana:secret@example.com/x");
        _prompts.Targets.Enqueue(null);

        await _operations.CopyAsync(_left, _right);

        Assert.Equal(
            [
                "target Copy 1 mem:///dst",
                "target Copy 1 mem:///dst The connection to the server was lost.",
                "target Copy 1 mem:///dst An address never includes a password: it is asked for when needed.",
            ],
            _prompts.Asked);
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("open ", StringComparison.Ordinal));
    });

    [Fact]
    public Task RelativeTargetsAreAskedAgain() => UiThread.Run(async () =>
    {
        // Relative to what? The process's working directory is a place the user never saw.
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Targets.Enqueue("dst");
        _prompts.Targets.Enqueue("~/dst");
        _prompts.Targets.Enqueue(null);

        await _operations.CopyAsync(_left, _right);

        Assert.Equal(
            ["target Copy 1 mem:///dst", "target Copy 1 mem:///dst “dst” is not an existing folder.", "target Copy 1 mem:///dst “~/dst” is not an existing folder."],
            _prompts.Asked);
        Assert.False(_fs.Exists("/dst/a.txt"));
    });

    [Fact]
    public Task ConflictsAreAskedThroughThePrompts() => UiThread.Run(async () =>
    {
        _fs.AddFile("/dst/a.txt", "old");
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Targets.Enqueue("/dst");
        _prompts.Conflicts.Enqueue(new ConflictAnswer(ConflictAction.Overwrite, ForAll: false));

        await _operations.CopyAsync(_left, _right);

        Assert.Equal(["target Copy 1 mem:///dst", "conflict /dst/a.txt"], _prompts.Asked);
        Assert.Equal("a", _fs.Content("/dst/a.txt"));
    });

    [Fact]
    public Task MoveThenUndoPutsEverythingBack() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        _prompts.Targets.Enqueue("/dst");

        await _operations.MoveAsync(_left, _right);

        Assert.Equal(["..", "c.txt"], Names(_left));
        Assert.Equal(["..", "a.txt", "b.txt"], Names(_right));

        await _operations.UndoAsync(_left, _right);

        Assert.Equal(["..", "a.txt", "b.txt", "c.txt"], Names(_left));
        Assert.Equal([".."], Names(_right));
        Assert.False(_operations.CanUndo);
    });

    [Fact]
    public Task ANewFolderGetsTheCursor() => UiThread.Run(async () =>
    {
        await ShowAsync();
        _prompts.FolderNames.Enqueue(" new ");

        await _operations.NewFolderAsync(_left, _right);

        Assert.True(_fs.Exists("/src/new"));
        Assert.Equal("new", _left.Rows[_left.SelectedIndex].Name);
    });

    [Fact]
    public Task AFolderNameWithASeparatorIsReportedAndNothingIsCreated() => UiThread.Run(async () =>
    {
        await ShowAsync();
        _prompts.FolderNames.Enqueue("x/y");

        await _operations.NewFolderAsync(_left, _right);

        Assert.Equal([["x/y: That name is not valid there."]], _prompts.Reports);
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("mkdir ", StringComparison.Ordinal));
    });

    [Fact]
    public Task ShiftF6RenamesTheCursorRowKeepsTheCursorOnItAndIsUndoable() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.NewNames.Enqueue("renamed.txt");

        await _operations.RenameAsync(_left, _right);

        Assert.Equal(["rename a.txt 1"], _prompts.Asked);   // the stem selected, the extension kept
        Assert.Equal("a", _fs.Content("/src/renamed.txt"));
        Assert.False(_fs.Exists("/src/a.txt"));
        Assert.Equal("renamed.txt", _left.Rows[_left.SelectedIndex].Name);
        Assert.Empty(_prompts.Reports);
        Assert.True(_operations.CanUndo);

        await _operations.UndoAsync(_left, _right);

        Assert.Equal(["..", "a.txt", "b.txt", "c.txt"], Names(_left));
    });

    [Fact]
    public Task AFolderIsOfferedWhole() => UiThread.Run(async () =>
    {
        _fs.AddDirectory("/src/photos.2024");
        await ShowAsync();
        Select(_left, "photos.2024");
        _prompts.NewNames.Enqueue(null);

        await _operations.RenameAsync(_left, _right);

        Assert.Equal(["rename photos.2024 11"], _prompts.Asked);
    });

    [Fact]
    public Task TheNameAsItWasRenamesNothing() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.NewNames.Enqueue("a.txt");

        await _operations.RenameAsync(_left, _right);

        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("rename ", StringComparison.Ordinal));
        Assert.False(_operations.CanUndo);
    });

    [Fact]
    public Task OnTheParentRowNothingIsAsked() => UiThread.Run(async () =>
    {
        await ShowAsync();
        _left.SelectedIndex = 0;

        await _operations.RenameAsync(_left, _right);

        Assert.Empty(_prompts.Asked);
    });

    [Fact]
    public Task MarksAreIgnoredAndKept() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Mark(_left, "b.txt");
        Mark(_left, "c.txt");
        Select(_left, "a.txt");
        _prompts.NewNames.Enqueue("z.txt");

        await _operations.RenameAsync(_left, _right);

        Assert.True(_fs.Exists("/src/z.txt"));
        Assert.True(_fs.Exists("/src/b.txt"));
        Assert.Equal(2, _left.MarkedCount);
    });

    [Fact]
    public Task AnInvalidNameIsAskedAgainWithWhyAndATakenOneIsReported() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.NewNames.Enqueue("x/y");
        _prompts.NewNames.Enqueue("b.txt");

        await _operations.RenameAsync(_left, _right);

        Assert.Equal(["rename a.txt 1", "rename a.txt 1 That name is not valid there."], _prompts.Asked);
        Assert.Equal("b", _fs.Content("/src/b.txt"));
        Assert.Equal("a", _fs.Content("/src/a.txt"));
        IReadOnlyList<string> report = Assert.Single(_prompts.Reports);
        Assert.Equal(["1 item failed:", "mem:///src/a.txt: Something else already has that name."], report);
    });

    /// <summary>The answer is never trimmed: a space added on purpose is part of the new name.</summary>
    [Fact]
    public Task TheNameIsTakenAsTyped() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.NewNames.Enqueue(" a.txt");

        await _operations.RenameAsync(_left, _right);

        Assert.True(_fs.Exists("/src/ a.txt"));
    });

    [Fact]
    public Task TheOtherPanelInsideTheRenamedFolderFollowsIt() => UiThread.Run(async () =>
    {
        _fs.AddDirectory("/src/d");
        _fs.AddDirectory("/src/d/inner");
        _fs.AddFile("/src/d/inner/x.txt", "x");
        await ShowAsync();
        await _right.LoadAsync(_fs.Path("/src/d/inner"));
        await _right.Completed;
        Select(_left, "d");
        _prompts.NewNames.Enqueue("e");

        await _operations.RenameAsync(_left, _right);

        Assert.Equal("/src/e/inner", _right.Path.Path);
        Assert.Equal(["..", "x.txt"], Names(_right));
        Assert.Empty(_prompts.Reports);
    });

    [Fact]
    public Task TrashIsConfirmedAndUndoable() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Deletes.Enqueue(true);

        await _operations.DeleteAsync(_left, _right, permanent: false);

        Assert.Equal(["delete Trash 1"], _prompts.Asked);
        Assert.False(_fs.Exists("/src/a.txt"));
        Assert.Equal(1, _fs.TrashCount);
        Assert.Equal(["..", "b.txt", "c.txt"], Names(_left));

        await _operations.UndoAsync(_left, _right);

        Assert.Equal("a", _fs.Content("/src/a.txt"));
    });

    [Fact]
    public Task DeclinedDeletionTouchesNothing() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Deletes.Enqueue(false);

        await _operations.DeleteAsync(_left, _right, permanent: true);

        Assert.Equal(["delete Permanent 1"], _prompts.Asked);
        Assert.True(_fs.Exists("/src/a.txt"));
        Assert.DoesNotContain(_fs.Calls, c => c.StartsWith("delete ", StringComparison.Ordinal));
    });

    [Fact]
    public Task WithoutATrashPermanentDeletionIsOfferedForThoseEntries() => UiThread.Run(async () =>
    {
        _fs.VolumesWithoutTrash.Add("/src");
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        _prompts.Deletes.Enqueue(true);
        _prompts.Deletes.Enqueue(true);

        await _operations.DeleteAsync(_left, _right, permanent: false);

        Assert.Equal(["delete Trash 2", "delete NoTrash 2"], _prompts.Asked);
        Assert.False(_fs.Exists("/src/a.txt"));
        Assert.False(_fs.Exists("/src/b.txt"));
        Assert.Equal(0, _fs.TrashCount);
        Assert.Empty(_prompts.Reports);
    });

    [Fact]
    public Task DecliningPermanentDeletionReportsTheEntriesWithoutATrash() => UiThread.Run(async () =>
    {
        _fs.VolumesWithoutTrash.Add("/src");
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Deletes.Enqueue(true);
        _prompts.Deletes.Enqueue(false);

        await _operations.DeleteAsync(_left, _right, permanent: false);

        Assert.True(_fs.Exists("/src/a.txt"));
        Assert.Equal([["1 item failed:", "mem:///src/a.txt: Its location has no trash."]], _prompts.Reports);
    });

    [Fact]
    public Task DecliningPermanentDeletionGivesOneReportWithEveryFailure() => UiThread.Run(async () =>
    {
        _fs.VolumesWithoutTrash.Add("/src");
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        await _fs.DeleteAsync(_fs.Path("/src/b.txt"), TestContext.Current.CancellationToken);   // gone before F8 runs
        _prompts.Deletes.Enqueue(true);
        _prompts.Deletes.Enqueue(false);

        await _operations.DeleteAsync(_left, _right, permanent: false);

        Assert.Equal(["delete Trash 2", "delete NoTrash 1"], _prompts.Asked);
        IReadOnlyList<string> report = Assert.Single(_prompts.Reports);
        Assert.Equal(3, report.Count);
        Assert.Equal("2 items failed:", report[0]);
        Assert.Contains("mem:///src/a.txt: Its location has no trash.", report);
        Assert.Contains("mem:///src/b.txt: It no longer exists.", report);
    });

    [Fact]
    public Task AcceptingPermanentDeletionReportsOnlyWhatStillFailed() => UiThread.Run(async () =>
    {
        _fs.VolumesWithoutTrash.Add("/src");
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "b.txt");
        await _fs.DeleteAsync(_fs.Path("/src/b.txt"), TestContext.Current.CancellationToken);
        _prompts.Deletes.Enqueue(true);
        _prompts.Deletes.Enqueue(true);

        await _operations.DeleteAsync(_left, _right, permanent: false);

        Assert.False(_fs.Exists("/src/a.txt"));
        Assert.Equal([["1 item failed:", "mem:///src/b.txt: It no longer exists."]], _prompts.Reports);
    });

    [Fact]
    public Task FailuresAndSkipsAreReportedOneLineEach() => UiThread.Run(async () =>
    {
        _fs.AddLink("/src/link", toDirectory: false, target: "/src/a.txt");
        _fs.FailOn(MemoryOp.OpenRead, "/src/a.txt", MemoryFault.Denied);
        await ShowAsync();
        Mark(_left, "a.txt");
        Mark(_left, "link");
        _prompts.Targets.Enqueue("/dst");

        await _operations.CopyAsync(_left, _right);

        Assert.Equal(
            [["1 item failed:", "mem:///src/a.txt: Permission denied.", "1 item was left alone:", "mem:///src/link: Links are not copied yet."]],
            _prompts.Reports);
    });

    [Fact]
    public Task ClosingWhileBusyAsksCancelsAndWaitsForTheOperationToStop() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Targets.Enqueue("/dst");
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _fs.BeforeCall = call =>
        {
            if (call.StartsWith("open /src/a.txt", StringComparison.Ordinal))
            {
                reading.Set();
                release.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        };

        Task copy = _operations.CopyAsync(_left, _right);
        await WindowHarness.Until(() => reading.IsSet);
        Assert.True(_operations.IsBusy);

        _prompts.QuitWhileBusy = false;
        Assert.False(await _operations.ConfirmCloseAsync());
        Assert.False(_operations.IsClosing);

        _prompts.QuitWhileBusy = true;
        Task<bool> close = _operations.ConfirmCloseAsync();
        Assert.False(close.IsCompleted);
        release.Set();

        Assert.True(await close);
        await copy;
        Assert.False(_fs.Exists("/dst/a.txt"));
        Assert.Empty(_prompts.Reports);
        Assert.Equal(["target Copy 1 mem:///dst", "quit", "quit"], _prompts.Asked);
    });

    [Fact]
    public Task ClosingWhileAConflictIsOpenAnswersItCancel() => UiThread.Run(async () =>
    {
        _fs.AddFile("/dst/a.txt", "old");
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Targets.Enqueue("/dst");
        _prompts.ConflictGate = new TaskCompletionSource();
        _prompts.Conflicts.Enqueue(new ConflictAnswer(ConflictAction.Overwrite, ForAll: true));   // too late to count

        Task copy = _operations.CopyAsync(_left, _right);
        await WindowHarness.Until(() => _prompts.Asked.Contains("conflict /dst/a.txt"));
        _prompts.QuitWhileBusy = true;
        Task<bool> close = _operations.ConfirmCloseAsync();
        await WindowHarness.Until(() => close.IsCompleted);

        Assert.True(await close);
        Assert.True(_prompts.LastConflictToken.IsCancellationRequested);
        _prompts.ConflictGate.SetResult();
        await copy;
        Assert.Equal("old", _fs.Content("/dst/a.txt"));
        Assert.Empty(_prompts.Reports);
    });

    [Fact]
    public Task ClosingWhenIdleAsksNothing() => UiThread.Run(async () =>
    {
        Assert.True(await _operations.ConfirmCloseAsync());
        Assert.Empty(_prompts.Asked);
    });

    [Fact]
    public Task ProgressIsShownWhileRunningAndClearedAfter() => UiThread.Run(async () =>
    {
        await ShowAsync();
        Select(_left, "a.txt");
        _prompts.Targets.Enqueue("/dst");
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _fs.BeforeCall = call =>
        {
            if (call.StartsWith("open /src/a.txt", StringComparison.Ordinal))
            {
                reading.Set();
                release.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        };

        Task copy = _operations.CopyAsync(_left, _right);
        await WindowHarness.Until(() => reading.IsSet);
        Assert.Equal("Copying", _operations.ProgressTitle);
        release.Set();
        await copy;

        // Progress posted before the end must not show up after it.
        Dispatcher.UIThread.RunJobs();
        Assert.False(_operations.IsBusy);
        Assert.Equal(string.Empty, _operations.ProgressTitle);
        Assert.Equal(string.Empty, _operations.ProgressText);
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
        await _left.LoadAsync(_fs.Path("/src"));
        await _left.Completed;
        await _right.LoadAsync(_fs.Path("/dst"));
        await _right.Completed;
    }
}
