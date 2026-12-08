using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Tests.Operations;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>The keyboard map on the real window: what M2 wires (Tab, Enter, Backspace, Alt+arrows).</summary>
public sealed class KeyboardTests
{
    private static readonly VfsPath Beta = VfsPath.Local(Listings.Under("beta"));

    [Fact]
    public async Task TabSwitchesTheActivePanel()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "a/")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "a/")));

        bool leftFirst = false, rightAfterTab = false, leftAfterSecondTab = false;
        await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                leftFirst = harness.ViewModel.Left.IsActive;

                Press(harness, PhysicalKey.Tab);
                rightAfterTab = harness.ViewModel.Right.IsActive && !harness.ViewModel.Left.IsActive;

                Press(harness, PhysicalKey.Tab);
                leftAfterSecondTab = harness.ViewModel.Left.IsActive;
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.True(leftFirst);
        Assert.True(rightAfterTab);
        Assert.True(leftAfterSecondTab);
    }

    [Fact]
    public async Task EnterThenBackspaceReturnsWithTheCursorOnTheFolder()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "alpha/", "beta/", "gamma/")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "alpha/", "beta/", "gamma/")));

        string? inside = null, cursorAfterBack = null, afterAltLeft = null, afterAltRight = null;
        await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                var left = harness.ViewModel.Left;

                // Cursor on "beta" with the arrow keys, as a user would: ".." is row 0.
                Press(harness, PhysicalKey.ArrowDown);
                Press(harness, PhysicalKey.ArrowDown);
                await WindowHarness.Until(() => left.SelectedIndex == 2);

                provider.Answer(new Listed(Listings.With(Beta, "inner.txt")));
                Press(harness, PhysicalKey.Enter);
                await WindowHarness.Until(() => left.Location == Beta.Path && left.Rows.Count == 2);
                inside = left.Location;

                provider.Answer(new Listed(Listings.With(Listings.Here, "alpha/", "beta/", "gamma/")));
                Press(harness, PhysicalKey.Backspace);
                await WindowHarness.Until(() => left.Location == Listings.Here.Path && left.Rows.Count == 4);
                cursorAfterBack = left.Rows[left.SelectedIndex].Name;

                provider.Answer(new Listed(Listings.With(Beta, "inner.txt")));
                Press(harness, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
                await WindowHarness.Until(() => left.Location == Beta.Path && left.Rows.Count == 2);
                afterAltLeft = left.Location;

                provider.Answer(new Listed(Listings.With(Listings.Here, "alpha/", "beta/", "gamma/")));
                Press(harness, PhysicalKey.ArrowRight, RawInputModifiers.Alt);
                await WindowHarness.Until(() => left.Location == Listings.Here.Path && left.Rows.Count == 4);
                afterAltRight = left.Rows[left.SelectedIndex].Name;
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(Beta.Path, inside);
        Assert.Equal("beta", cursorAfterBack);
        Assert.Equal(Beta.Path, afterAltLeft);
        Assert.Equal("beta", afterAltRight);
    }

    [Fact]
    public async Task TypingInTheFilterKeepsTheCaretThere()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "src/", "a.cs", "b.cs", "readme.md")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "src/", "a.cs", "b.cs", "readme.md")));

        string? filter = null;
        bool stillInBox = false;
        int rows = 0;
        await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                var left = harness.ViewModel.Left;
                TextBox box = harness.Window.GetVisualDescendants().OfType<TextBox>()
                    .First(t => t.Name != "LocationBox" && ReferenceEquals(t.DataContext, left));
                box.Focus();

                foreach (string key in (string[])["*", ".", "c", "s"])
                {
                    harness.Window.KeyTextInput(key);
                    await left.Settled;
                    await WindowHarness.Until(() => true);
                }

                filter = left.FilterText;
                stillInBox = ReferenceEquals(harness.Window.FocusManager?.GetFocusedElement(), box);
                rows = left.Rows.Count;
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal("*.cs", filter);
        Assert.True(stillInBox);
        Assert.Equal(4, rows);
    }

    [Fact]
    public async Task InsertShiftArrowsAndSpaceMarkRowsButNotInATextBox()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt", "b.txt", "c.txt", "d.txt")));
        provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt", "b.txt", "c.txt", "d.txt")));

        string[] marked = [];
        int cursor = -1, marksAfterSpaceInBox = -1, marksAfterFilter = -1;
        await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                var left = harness.ViewModel.Left;

                Press(harness, PhysicalKey.ArrowDown);                          // a.txt
                Press(harness, PhysicalKey.Insert);                             // mark a, to b
                Press(harness, PhysicalKey.ArrowDown, RawInputModifiers.Shift); // mark b, to c
                Press(harness, PhysicalKey.ArrowDown);                          // d
                Press(harness, PhysicalKey.Space);                              // mark d, stay
                marked = [.. left.Selection().Select(p => p.Path)];
                cursor = left.SelectedIndex;

                TextBox box = harness.Window.GetVisualDescendants().OfType<TextBox>()
                    .First(t => t.Name != "LocationBox" && ReferenceEquals(t.DataContext, left));
                box.Focus();
                Press(harness, PhysicalKey.Space);   // typing, not marking: d stays marked
                marksAfterSpaceInBox = left.MarkedCount;

                box.Text = "a";
                await left.Settled;
                marksAfterFilter = left.MarkedCount;
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal([Listings.Under("a.txt"), Listings.Under("b.txt"), Listings.Under("d.txt")], marked);
        Assert.Equal(4, cursor);
        Assert.Equal(3, marksAfterSpaceInBox);
        Assert.Equal(1, marksAfterFilter);   // the filter hides b and d: their marks go (docs/adr/0014)
    }

    [Fact]
    public async Task PageKeysMoveTheCursorAPageAndArrowsGoOnFromThere()
    {
        string[] names = new string[200];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = $"f{i:000}.txt";
        }

        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));

        int afterPageDown = -1, afterArrow = -1, afterPageUp = -1, afterEnd = -1, afterHome = -1, rows = 0;
        bool cursorFocused = false;
        await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                var left = harness.ViewModel.Left;
                rows = left.Rows.Count;

                Press(harness, PhysicalKey.PageDown);
                await WindowHarness.Until(() => true);
                afterPageDown = left.SelectedIndex;
                cursorFocused = harness.Window.FocusManager?.GetFocusedElement() is ListBoxItem { IsSelected: true };

                Press(harness, PhysicalKey.ArrowDown);
                afterArrow = left.SelectedIndex;

                Press(harness, PhysicalKey.PageUp);
                afterPageUp = left.SelectedIndex;

                Press(harness, PhysicalKey.End);
                afterEnd = left.SelectedIndex;

                Press(harness, PhysicalKey.Home);
                afterHome = left.SelectedIndex;
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.True(afterPageDown > 1, $"PageDown left the cursor at {afterPageDown}");
        Assert.True(cursorFocused);
        Assert.Equal(afterPageDown + 1, afterArrow);
        Assert.Equal(1, afterPageUp);   // back the same page from one past it
        Assert.Equal(rows - 1, afterEnd);
        Assert.Equal(0, afterHome);
    }

    [Fact]
    public async Task FunctionKeysAndUndoAskForTheirOperationButNotFromATextBox()
    {
        // Writable: in a read-only location the keys refuse before asking (ArchivePanelTests).
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/here");
        fs.AddFile("/here/a.txt", "a");
        fs.AddFile("/here/b.txt", "b");

        List<string> asked = [];
        int askedAfterTextBox = -1;
        await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(fs, fs.Path("/here"));
                var prompts = new ScriptedPrompts();
                prompts.Targets.Enqueue(null);
                prompts.Targets.Enqueue(null);
                prompts.NewNames.Enqueue(null);
                prompts.NewNames.Enqueue(null);
                prompts.FolderNames.Enqueue(null);
                prompts.Deletes.Enqueue(false);
                prompts.Deletes.Enqueue(false);
                harness.Operations.Prompts = prompts;
                await harness.ShowAsync();

                Press(harness, PhysicalKey.ArrowDown);   // a.txt
                Press(harness, PhysicalKey.F5);
                Press(harness, PhysicalKey.F6);
                Press(harness, PhysicalKey.F6, RawInputModifiers.Shift);
                Press(harness, PhysicalKey.F2);
                Press(harness, PhysicalKey.F7);
                Press(harness, PhysicalKey.F8);
                Press(harness, PhysicalKey.F8, RawInputModifiers.Shift);
                Press(harness, PhysicalKey.Z, RawInputModifiers.Control);   // nothing to undo: asks nothing
                Press(harness, PhysicalKey.Z, RawInputModifiers.Meta);
                await WindowHarness.Until(() => prompts.Asked.Count == 7);
                asked = prompts.Asked;

                TextBox box = harness.Window.GetVisualDescendants().OfType<TextBox>()
                    .First(t => t.Name != "LocationBox" && ReferenceEquals(t.DataContext, harness.ViewModel.Left));
                box.Focus();
                Press(harness, PhysicalKey.F5);
                Press(harness, PhysicalKey.F8);
                Press(harness, PhysicalKey.F6, RawInputModifiers.Shift);
                Press(harness, PhysicalKey.F2);
                askedAfterTextBox = prompts.Asked.Count;
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(["target Copy 1 mem:///here", "target Move 1 mem:///here", "rename a.txt 1", "rename a.txt 1", "folder", "delete Trash 1", "delete Permanent 1"], asked);
        Assert.Equal(7, askedAfterTextBox);
    }

    /// <summary>
    /// The system's own delete keys ask the same question as F8 and Shift+F8 (docs/adr/0055): ⌘⌫ and ⌘⌥⌫ on macOS,
    /// Delete and Shift+Delete elsewhere. In a text box they edit text.
    /// </summary>
    [Fact]
    public async Task TheSystemsDeleteKeysAskAsF8Does()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/here");
        fs.AddFile("/here/a.txt", "a");
        bool mac = OperatingSystem.IsMacOS();
        (PhysicalKey key, RawInputModifiers trash, RawInputModifiers permanent) = mac
            ? (PhysicalKey.Backspace, RawInputModifiers.Meta, RawInputModifiers.Meta | RawInputModifiers.Alt)
            : (PhysicalKey.Delete, RawInputModifiers.None, RawInputModifiers.Shift);

        (List<string> asked, int afterTextBox) = await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(fs, fs.Path("/here"));
                var prompts = new ScriptedPrompts();
                prompts.Deletes.Enqueue(false);
                prompts.Deletes.Enqueue(false);
                harness.Operations.Prompts = prompts;
                await harness.ShowAsync();

                Press(harness, PhysicalKey.ArrowDown);   // a.txt
                Press(harness, key, trash);
                Press(harness, key, permanent);
                await WindowHarness.Until(() => prompts.Asked.Count == 2);

                TextBox box = harness.Window.GetVisualDescendants().OfType<TextBox>()
                    .First(t => t.Name != "LocationBox" && ReferenceEquals(t.DataContext, harness.ViewModel.Left));
                box.Focus();
                Press(harness, key, trash);
                return (prompts.Asked, prompts.Asked.Count);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(["delete Trash 1", "delete Permanent 1"], asked);
        Assert.Equal(2, afterTextBox);
    }

    /// <summary>
    /// Shift+F6 in the real window (docs/adr/0053): the dialog offers the name with only its stem selected, so what is
    /// typed keeps the extension; Enter renames and the cursor stays on the entry.
    /// </summary>
    [Fact]
    public async Task ShiftF6AsksTheNewNameWithTheStemSelected()
    {
        var fs = new MemoryFileSystem();
        fs.AddDirectory("/here");
        fs.AddFile("/here/notes.txt", "n");
        fs.AddFile("/here/z.txt", "z");

        (string text, int start, int end, string cursor) = await Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(fs, fs.Path("/here"));
                await harness.ShowAsync();
                Window window = harness.Window;
                Press(harness, PhysicalKey.ArrowDown);   // notes.txt
                Press(harness, PhysicalKey.F6, RawInputModifiers.Shift);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 1 && window.OwnedWindows[0].IsVisible);
                Window dialog = window.OwnedWindows[0];
                TextBox box = dialog.FindControl<TextBox>("InputBox")!;
                await WindowHarness.Until(() => box.IsFocused);
                (string text, int start, int end) = (box.Text ?? string.Empty, box.SelectionStart, box.SelectionEnd);
                Snapshots.Save(dialog, "dialog-rename");

                dialog.KeyTextInput("ideas");
                dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                await WindowHarness.Until(() => window.OwnedWindows.Count == 0 && fs.Exists("/here/ideas.txt"));
                await harness.ViewModel.Operations.Settled;
                PanelViewModel left = harness.ViewModel.Left;
                return (text, start, end, left.Rows[left.SelectedIndex].Name);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(("notes.txt", 0, 5), (text, start, end));
        Assert.Equal("ideas.txt", cursor);
        Assert.False(fs.Exists("/here/notes.txt"));
    }

    internal static HeadlessUnitTestSession Session() =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(KeyboardTests).Assembly);

    private static void Press(WindowHarness harness, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        harness.Window.KeyPressQwerty(key, modifiers);
        harness.Window.KeyReleaseQwerty(key, modifiers);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}
