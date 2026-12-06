using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Transfers;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>The real dialogs, driven with the keyboard: Enter, Esc, typing, and closing when cancelled (docs/adr/0014).</summary>
public sealed class DialogTests
{
    [Fact]
    public Task TheTargetIsPrefilledSelectedAndEnterAcceptsWhatWasTyped() => WithOwner(async (owner, prompts) =>
    {
        Task<string?> target = prompts.AskTargetAsync(TransferKind.Copy, 2, "/dst", null);
        DialogWindow dialog = Open(owner);
        TextBox box = dialog.FindControl<TextBox>("InputBox")!;

        Assert.Equal("Copy", dialog.Title);
        Assert.Equal("/dst", box.Text);
        Assert.True(box.IsFocused);
        Assert.Equal(4, box.SelectionEnd - box.SelectionStart);

        dialog.KeyTextInput("/other");
        Press(dialog, PhysicalKey.Enter);

        Assert.Equal("/other", await target);
    });

    [Fact]
    public Task PickingAFormatSwapsTheSuffixTheArchivesNameEndsIn() => WithOwner(async (owner, prompts) =>
    {
        PackFormat[] formats = [new("ZIP", ".zip"), new("TAR", ".tar"), new("TAR.GZ", ".tar.gz")];
        Task<string?> archive = prompts.AskPackAsync(1, "/dst/docs.zip", formats, 0, null);
        DialogWindow dialog = Open(owner);
        ComboBox list = dialog.FindControl<ComboBox>("OptionsList")!;
        TextBox box = dialog.FindControl<TextBox>("InputBox")!;

        Assert.Equal("Pack", dialog.Title);
        Assert.Equal(["ZIP", "TAR", "TAR.GZ"], list.Items.Cast<string>());

        list.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("/dst/docs.tar.gz", box.Text);
        list.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("/dst/docs.tar", box.Text);

        Press(dialog, PhysicalKey.Enter);
        Assert.Equal("/dst/docs.tar", await archive);
    });

    [Fact]
    public Task TheUnpackDialogKeepsItsCheckBoxInTheAnswer() => WithOwner(async (owner, prompts) =>
    {
        Task<UnpackChoice?> choice = prompts.AskUnpackAsync(2, "/dst", folderPerArchive: true, null);
        DialogWindow dialog = Open(owner);
        CheckBox box = dialog.GetVisualDescendants().OfType<CheckBox>().Single(c => c.IsVisible);

        Assert.Equal("Unpack", dialog.Title);
        Assert.True(box.IsChecked);
        box.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Press(dialog, PhysicalKey.Enter);

        Assert.Equal(new UnpackChoice("/dst", false), await choice);
    });

    [Fact]
    public Task TheUnselectDialogOffersTheLastPatternAndKeepsItsCheckBox() => WithOwner(async (owner, prompts) =>
    {
        Task<MarkChoice?> choice = prompts.AskMarkPatternAsync(mark: false, "*.txt", folders: true);
        DialogWindow dialog = Open(owner);
        TextBox input = dialog.FindControl<TextBox>("InputBox")!;
        CheckBox box = dialog.GetVisualDescendants().OfType<CheckBox>().Single(c => c.IsVisible);

        Assert.Equal("Unselect", dialog.Title);
        Assert.Equal("*.txt", input.Text);
        Assert.Equal(5, input.SelectionEnd - input.SelectionStart);
        Assert.True(box.IsChecked);
        Press(dialog, PhysicalKey.Enter);

        Assert.Equal(new MarkChoice("*.txt", true), await choice);
    });

    [Fact]
    public Task EscCancelsATextQuestion() => WithOwner(async (owner, prompts) =>
    {
        Task<string?> name = prompts.AskFolderNameAsync();
        DialogWindow dialog = Open(owner);
        dialog.KeyTextInput("new");
        Press(dialog, PhysicalKey.Escape);

        Assert.Null(await name);
    });

    [Fact]
    public Task TheProblemWithTheLastAnswerIsShown() => WithOwner(async (owner, prompts) =>
    {
        Task<string?> target = prompts.AskTargetAsync(TransferKind.Move, 1, "/x", "“/x” is not an existing folder.");
        DialogWindow dialog = Open(owner);

        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "“/x” is not an existing folder." && t.IsEffectivelyVisible);
        Press(dialog, PhysicalKey.Escape);
        Assert.Null(await target);
    });

    [Fact]
    public Task EnterConfirmsTheTrashButNeverAPermanentDeletion() => WithOwner(async (owner, prompts) =>
    {
        Task<bool> trash = prompts.ConfirmDeleteAsync(DeleteKind.Trash, 3);
        Press(Open(owner), PhysicalKey.Enter);
        Assert.True(await trash);

        Task<bool> permanent = prompts.ConfirmDeleteAsync(DeleteKind.Permanent, 3);
        Press(Open(owner), PhysicalKey.Enter);
        Assert.False(await permanent);

        Task<bool> noTrash = prompts.ConfirmDeleteAsync(DeleteKind.NoTrash, 1);
        Press(Open(owner), PhysicalKey.Enter);
        Assert.False(await noTrash);
    });

    [Fact]
    public Task APermanentDeletionTakesADeliberateClick() => WithOwner(async (owner, prompts) =>
    {
        Task<bool> permanent = prompts.ConfirmDeleteAsync(DeleteKind.Permanent, 1);
        DialogWindow dialog = Open(owner);
        Button delete = Choice(dialog, "Delete permanently");

        Assert.Contains("danger", delete.Classes);
        delete.Command!.Execute(null);

        Assert.True(await permanent);
    });

    [Fact]
    public Task AConflictShowsBothSidesAndAnswersWithTheCheckBox() => WithOwner(async (owner, prompts) =>
    {
        Task<ConflictAnswer> conflict = prompts.AskConflictAsync(Entry("/dst/a.txt", 2048, 2020), Entry("/src/a.txt", 10, 2024), CancellationToken.None);
        DialogWindow dialog = Open(owner);
        string[] texts = [.. dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

        Assert.Contains("“a.txt” already exists in the target folder.", texts);
        Assert.Contains(texts, t => t.StartsWith("Existing: 2", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.StartsWith("Incoming: 10", StringComparison.Ordinal));

        dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
        Choice(dialog, "Overwrite if older").Command!.Execute(null);

        Assert.Equal(new ConflictAnswer(ConflictAction.OverwriteOlder, ForAll: true), await conflict);
    });

    [Fact]
    public Task EnterSkipsAConflictAndEscCancelsTheOperation() => WithOwner(async (owner, prompts) =>
    {
        Task<ConflictAnswer> first = prompts.AskConflictAsync(Entry("/d/a", 1, 2020), Entry("/s/a", 1, 2020), CancellationToken.None);
        Press(Open(owner), PhysicalKey.Enter);
        Assert.Equal(new ConflictAnswer(ConflictAction.Skip, ForAll: false), await first);

        Task<ConflictAnswer> second = prompts.AskConflictAsync(Entry("/d/a", 1, 2020), Entry("/s/a", 1, 2020), CancellationToken.None);
        Press(Open(owner), PhysicalKey.Escape);
        Assert.Equal(new ConflictAnswer(ConflictAction.Cancel, ForAll: true), await second);
    });

    [Fact]
    public Task ACancelledOperationClosesItsConflictDialog() => WithOwner(async (owner, prompts) =>
    {
        using var cancel = new CancellationTokenSource();
        Task<ConflictAnswer> conflict = prompts.AskConflictAsync(Entry("/d/a", 1, 2020), Entry("/s/a", 1, 2020), cancel.Token);
        Open(owner);

        await cancel.CancelAsync();
        await WindowHarness.Until(() => conflict.IsCompleted);

        Assert.Equal(ConflictAction.Cancel, (await conflict).Action);
        Assert.Empty(owner.OwnedWindows);
    });

    [Fact]
    public Task QuittingWhileBusyDefaultsToKeepingTheOperation() => WithOwner(async (owner, prompts) =>
    {
        Task<bool> quit = prompts.ConfirmQuitWhileBusyAsync();
        Press(Open(owner), PhysicalKey.Enter);
        Assert.False(await quit);
    });

    [Fact]
    public Task TheReportListsEveryLineAndCloses() => WithOwner(async (owner, prompts) =>
    {
        Task report = prompts.ShowReportAsync(["1 item failed:", "/a: Permission denied."]);
        DialogWindow dialog = Open(owner);
        string[] texts = [.. dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

        Assert.Equal("Operation finished with problems", dialog.Title);
        Assert.Contains("/a: Permission denied.", texts);
        Press(dialog, PhysicalKey.Escape);
        await report;
    });

    [Fact]
    public Task AQuestionWaitsForTheOneOnScreen() => WithOwner(async (owner, prompts) =>
    {
        // The user is typing a target when a running copy hits a conflict: their Enter must not answer it.
        Task<string?> target = prompts.AskTargetAsync(TransferKind.Copy, 1, "/dst", null);
        DialogWindow first = Open(owner);
        Task<ConflictAnswer> conflict = prompts.AskConflictAsync(Entry("/d/a", 1, 2020), Entry("/s/a", 1, 2020), CancellationToken.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(first, Assert.Single(owner.OwnedWindows));

        Press(first, PhysicalKey.Enter);
        Assert.Equal("/dst", await target);

        DialogWindow second = await WaitOpenAsync(owner);
        Assert.Equal("Already exists", second.Title);
        Press(second, PhysicalKey.Escape);
        Assert.Equal(ConflictAction.Cancel, (await conflict).Action);
    });

    [Fact]
    public Task AQueuedQuestionWhoseOperationWasCancelledIsNeverShown() => WithOwner(async (owner, prompts) =>
    {
        Task<string?> target = prompts.AskTargetAsync(TransferKind.Copy, 1, "/dst", null);
        DialogWindow first = Open(owner);
        using var cancel = new CancellationTokenSource();
        Task<ConflictAnswer> conflict = prompts.AskConflictAsync(Entry("/d/a", 1, 2020), Entry("/s/a", 1, 2020), cancel.Token);
        await cancel.CancelAsync();

        Press(first, PhysicalKey.Escape);
        await target;

        Assert.Equal(ConflictAction.Cancel, (await conflict).Action);
        Assert.Empty(owner.OwnedWindows);
    });

    [Fact]
    public Task AHugeReportOnlyRealizesTheLinesInView() => WithOwner(async (owner, prompts) =>
    {
        string[] lines = [.. Enumerable.Range(0, 50_000).Select(i => $"/denied/{i}: Permission denied.")];
        Task report = prompts.ShowReportAsync(lines);
        DialogWindow dialog = Open(owner);

        int realized = dialog.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text?.StartsWith("/denied/", StringComparison.Ordinal) == true);
        Assert.InRange(realized, 1, 200);
        Press(dialog, PhysicalKey.Enter);
        await report;
    });

    [Fact]
    public Task DialogsFollowTheWindowsReadingDirection() => WithOwner(async (owner, prompts) =>
    {
        owner.FlowDirection = FlowDirection.RightToLeft;
        Task<string?> name = prompts.AskFolderNameAsync();
        DialogWindow dialog = Open(owner);

        Assert.Equal(FlowDirection.RightToLeft, dialog.FlowDirection);
        Press(dialog, PhysicalKey.Escape);
        await name;
    });

    private static Task WithOwner(Func<Window, WindowPrompts, Task> body) => UiThread.Run(async () =>
    {
        var owner = new Window { Width = 800, Height = 600 };
        owner.Show();
        try
        {
            await body(owner, new WindowPrompts(owner, Formats.Invariant()));
        }
        finally
        {
            owner.Close();
        }
    });

    private static DialogWindow Open(Window owner)
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.IsType<DialogWindow>(Assert.Single(owner.OwnedWindows));
    }

    private static async Task<DialogWindow> WaitOpenAsync(Window owner)
    {
        await WindowHarness.Until(() => owner.OwnedWindows.Count == 1 && owner.OwnedWindows[0].IsVisible);
        return Assert.IsType<DialogWindow>(owner.OwnedWindows[0]);
    }

    private static Button Choice(DialogWindow dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == label);

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        if (window.IsVisible)   // Enter and Esc close the dialog on the press
        {
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static EntrySnapshot Entry(string path, long size, int year) =>
        new(VfsPath.Local(path), FileEntryKind.File, FileEntryAttributes.None, size, new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks, null, null);
}
