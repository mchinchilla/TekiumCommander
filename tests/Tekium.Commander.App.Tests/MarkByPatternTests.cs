using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Tests.Operations;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>+ and − mark and unmark by pattern, * inverts, Ctrl/Cmd+A marks all (docs/adr/0050).</summary>
public sealed class MarkByPatternTests : IDisposable
{
    private readonly ScriptedProvider _provider = new();
    private readonly PanelViewModel _panel;

    public MarkByPatternTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog, Formats.Invariant());
    }

    [Fact]
    public Task MarksTheMatchingFilesAndRecolorsRowsAlreadyShown() => UiThread.Run(async () =>
    {
        await ShowAsync("docs.txt/", "a.txt", "b.cs", "c.TXT");   // rows: .., docs.txt, a.txt, b.cs, c.TXT
        bool shownBefore = _panel.Rows[2].IsMarked;   // realizes the rows, as the screen would

        int changed = _panel.MarkMatching(Parse("*.txt"), mark: true, folders: false);

        Assert.False(shownBefore);
        Assert.Equal(2, changed);
        Assert.Equal(2, _panel.MarkedCount);
        Assert.True(_panel.Rows[2].IsMarked);
        Assert.True(_panel.Rows[4].IsMarked);
        Assert.False(_panel.Rows[1].IsMarked);   // a folder, though its name matches
        Assert.False(_panel.Rows[0].IsMarked);
    });

    [Fact]
    public Task FoldersCountWhenAsked() => UiThread.Run(async () =>
    {
        await ShowAsync("docs.txt/", "a.txt");

        _panel.MarkMatching(Parse("*"), mark: true, folders: true);

        Assert.Equal(2, _panel.MarkedCount);
        Assert.False(_panel.Rows[0].IsMarked);   // never ".."
    });

    [Fact]
    public Task UnmarkingLeavesTheOtherMarks() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt", "b.cs", "c.txt");
        _panel.MarkMatching(Parse("*"), mark: true, folders: false);
        _ = _panel.Rows[1].IsMarked;

        int changed = _panel.MarkMatching(Parse("*.txt"), mark: false, folders: false);

        Assert.Equal(2, changed);
        Assert.Equal(1, _panel.MarkedCount);
        Assert.False(_panel.Rows[1].IsMarked);
        Assert.True(_panel.Rows[2].IsMarked);
    });

    [Fact]
    public Task WhatTheFilterHidesIsNotMarked() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt", "b.cs", "c.txt");
        _panel.FilterText = "a";
        await _panel.Settled;

        _panel.MarkMatching(Parse("*"), mark: true, folders: false);
        _panel.FilterText = string.Empty;
        await _panel.Settled;

        Assert.Equal(1, _panel.MarkedCount);
        Assert.True(_panel.Rows[_panel.Rows.IndexOfName("a.txt")].IsMarked);
    });

    [Fact]
    public async Task PlusAsksForAPatternAndMarksAndStartsNoSearch()
    {
        List<string> asked = [];
        int marked = -1;
        string typed = "unset";
        await RunWindow(realPrompts: false, names: ["a.txt", "b.cs", "c.txt"], async (harness, left, prompts) =>
        {
            prompts.MarkPatterns.Enqueue(new MarkChoice("*.txt", false));
            Type(harness, "+");
            await WindowHarness.Until(() => left.MarkedCount > 0);
            marked = left.MarkedCount;
            typed = left.TypedText;
            asked = prompts.Asked;
        });

        Assert.Equal(["mark * False"], asked);
        Assert.Equal(2, marked);
        Assert.Equal(string.Empty, typed);
    }

    [Fact]
    public async Task MinusUnmarksAndTheLastPatternIsOfferedAgain()
    {
        List<string> asked = [];
        int marked = -1;
        await RunWindow(realPrompts: false, names: ["a.txt", "b.cs", "c.txt"], async (harness, left, prompts) =>
        {
            prompts.MarkPatterns.Enqueue(new MarkChoice(" *.txt;*.cs ", true));
            prompts.MarkPatterns.Enqueue(new MarkChoice("*.cs", true));
            Type(harness, "+");
            await WindowHarness.Until(() => left.MarkedCount == 3);
            Type(harness, "-");
            await WindowHarness.Until(() => left.MarkedCount == 2);
            marked = left.MarkedCount;
            asked = prompts.Asked;
        });

        Assert.Equal(["mark * False", "unmark *.txt;*.cs True"], asked);
        Assert.Equal(2, marked);
    }

    [Fact]
    public async Task AnEmptyPatternOrCancelMarksNothing()
    {
        int marked = -1;
        List<string> asked = [];
        await RunWindow(realPrompts: false, names: ["a.txt"], async (harness, left, prompts) =>
        {
            prompts.MarkPatterns.Enqueue(new MarkChoice("  ", false));
            prompts.MarkPatterns.Enqueue(null);
            Type(harness, "+");
            Type(harness, "+");
            await WindowHarness.Until(() => prompts.Asked.Count == 2);
            marked = left.MarkedCount;
            asked = prompts.Asked;
        });

        Assert.Equal(0, marked);
        Assert.Equal(["mark * False", "mark * False"], asked);   // an empty answer is not remembered
    }

    /// <summary>The real dialog: + pressed as a US keyboard sends it (Shift+=, then its text) leaves no "+" in the box.</summary>
    [Fact]
    public async Task PlusOpensTheRealDialogAndEnterMarksWhatWasTyped()
    {
        string? title = null, offered = null;
        int dialogs = -1, marked = -1;
        bool rowsFocused = false;
        await RunWindow(realPrompts: true, names: ["a.txt", "b.cs", "c.txt"], async (harness, left, _) =>
        {
            harness.Window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Shift);
            harness.Window.KeyTextInput("+");
            harness.Window.KeyReleaseQwerty(PhysicalKey.Equal, RawInputModifiers.Shift);
            await WindowHarness.Until(() => harness.Window.OwnedWindows is [DialogWindow { IsVisible: true }]);
            var dialog = (DialogWindow)harness.Window.OwnedWindows[0];
            title = dialog.Title;
            offered = dialog.FindControl<TextBox>("InputBox")!.Text;
            dialogs = harness.Window.OwnedWindows.Count;

            dialog.KeyTextInput("*.txt");
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await WindowHarness.Until(() => left.MarkedCount > 0 && harness.Window.OwnedWindows.Count == 0);
            marked = left.MarkedCount;
            rowsFocused = harness.Window.FocusManager?.GetFocusedElement() is Control { DataContext: FileRow or PanelViewModel };
        });

        Assert.Equal("Select", title);
        Assert.Equal("*", offered);
        Assert.Equal(1, dialogs);
        Assert.Equal(2, marked);
        Assert.True(rowsFocused);
    }

    [Fact]
    public async Task WhileTypingAheadPlusIsPartOfTheName()
    {
        string? landed = null;
        List<string> asked = [];
        await RunWindow(realPrompts: false, names: ["c/", "c++/", "cat.txt"], async (harness, left, prompts) =>
        {
            Type(harness, "c");
            Type(harness, "+");
            await WindowHarness.Until(() => true);
            landed = left.Rows[left.SelectedIndex].Name;
            asked = prompts.Asked;
        });

        Assert.Equal("c++", landed);
        Assert.Empty(asked);
    }

    [Fact]
    public Task MarkAllMarksFoldersTooButNeverTheParent() => UiThread.Run(async () =>
    {
        await ShowAsync("d/", "a.txt", "b.cs");
        _ = _panel.Rows[1].IsMarked;

        _panel.MarkAll();

        Assert.Equal(3, _panel.MarkedCount);
        Assert.True(_panel.Rows[1].IsMarked);
        Assert.False(_panel.Rows[0].IsMarked);
    });

    [Fact]
    public Task InvertingFlipsFoldersAndFilesAlike() => UiThread.Run(async () =>
    {
        await ShowAsync("d/", "e/", "a.txt", "b.cs", "c.txt");   // rows: .., d, e, a.txt, b.cs, c.txt
        _panel.SelectedIndex = 1;
        _panel.ToggleMarkAndMove(0);   // d
        _panel.SelectedIndex = 3;
        _panel.ToggleMarkAndMove(0);   // a.txt
        _ = _panel.Rows[4].IsMarked;

        _panel.InvertMarks();

        Assert.Equal(
            [Listings.Under("e"), Listings.Under("b.cs"), Listings.Under("c.txt")],
            [.. _panel.Selection().Select(p => p.Path)]);
        Assert.True(_panel.Rows[4].IsMarked);
        Assert.False(_panel.Rows[3].IsMarked);
        Assert.True(_panel.Rows[2].IsMarked);
        Assert.False(_panel.Rows[1].IsMarked);
        Assert.False(_panel.Rows[0].IsMarked);   // ".." never
    });

    [Fact]
    public Task WhatTheFilterHidesIsNotInverted() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt", "b.cs");
        _panel.FilterText = "*.txt";
        await _panel.Settled;

        _panel.InvertMarks();
        _panel.FilterText = string.Empty;
        await _panel.Settled;

        Assert.Equal([Listings.Under("a.txt")], [.. _panel.Selection().Select(p => p.Path)]);
    });

    [Fact]
    public async Task StarInvertsAndCtrlOrCmdAMarksAll()
    {
        int afterStar = -1, afterAll = -1;
        await RunWindow(realPrompts: false, names: ["d/", "a.txt", "b.cs"], async (harness, left, _) =>
        {
            harness.Window.KeyPressQwerty(PhysicalKey.Digit8, RawInputModifiers.Shift);
            harness.Window.KeyTextInput("*");
            harness.Window.KeyReleaseQwerty(PhysicalKey.Digit8, RawInputModifiers.Shift);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            afterStar = left.MarkedCount;

            left.ClearMarks();
            RawInputModifiers command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            harness.Window.KeyPressQwerty(PhysicalKey.A, command);
            harness.Window.KeyReleaseQwerty(PhysicalKey.A, command);
            await WindowHarness.Until(() => true);
            afterAll = left.MarkedCount;
        });

        Assert.Equal(3, afterStar);   // the folder too, as in Total Commander
        Assert.Equal(3, afterAll);
    }

    [Fact]
    public async Task WhileTypingAheadStarIsPartOfTheName()
    {
        string? landed = null;
        int marked = -1;
        await RunWindow(realPrompts: false, names: ["a/", "a*b/", "ab.txt"], async (harness, left, _) =>
        {
            Type(harness, "a");
            Type(harness, "*");
            await WindowHarness.Until(() => true);
            landed = left.Rows[left.SelectedIndex].Name;
            marked = left.MarkedCount;
        });

        Assert.Equal("a*b", landed);
        Assert.Equal(0, marked);
    }

    public void Dispose() => _panel.Dispose();

    private static MarkPattern Parse(string text) =>
        MarkPattern.TryParse(text, out MarkPattern? pattern) ? pattern : throw new ArgumentException(text, nameof(text));

    private async Task ShowAsync(params string[] names)
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        await _panel.LoadAsync(Listings.Here);
    }

    private static Task<int> RunWindow(bool realPrompts, string[] names, Func<WindowHarness, PanelViewModel, ScriptedPrompts, Task> body)
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        return KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                var prompts = new ScriptedPrompts();
                if (!realPrompts)
                {
                    harness.Operations.Prompts = prompts;
                }

                await harness.ShowAsync();
                await body(harness, harness.ViewModel.Left, prompts);
                return 0;
            },
            TestContext.Current.CancellationToken);
    }

    /// <summary>Text as a keyboard sends it: + is Shift+= on some layouts and its own key on others, so only the text.</summary>
    private static void Type(WindowHarness harness, string text)
    {
        harness.Window.KeyTextInput(text);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}
