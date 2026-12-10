using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Finding text in the text viewer, on the real window with the real plugin (docs/adr/0061).</summary>
public sealed class ViewerFindTests : IDisposable
{
    private const int FarColumn = 3000;

    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-viewer-find-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public ViewerFindTests()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 3000; i++)
        {
            text.Append(i switch
            {
                9 => "alpha\tneedle here",
                1800 => new string('x', FarColumn) + "needle",
                2499 => "second needle and Needle",
                2700 => new string('y', 5000) + "hidden",
                _ => "line " + i,
            }).Append('\n');
        }

        File.WriteAllText(Path.Combine(_folder, "find.txt"), text.ToString());
    }

    [Fact]
    public Task F7OpensTheBarAndEnterGoesFromMatchToMatchAndRoundAgain() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ViewerWindow window, TextViewerViewModel viewer) = await ViewAsync(harness, "find.txt");
        TextLinesView lines = window.FindControl<TextLinesView>("Lines")!;
        FindBar bar = window.FindControl<FindBar>("Bar")!;
        TextBox box = bar.FindControl<TextBox>("Box")!;
        Assert.False(bar.IsVisible);

        Press(window, PhysicalKey.F7);
        Assert.True(bar.IsVisible);
        Assert.True(box.IsFocused);
        window.KeyTextInput("needle");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("needle", viewer.Find.Text);

        // After a tab: the match is at character 6 of the file's line and at column 8 of the line shown.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Found?.Line == 9);
        Assert.Equal(new TextFound(9, 6, 6, 8, 6), viewer.Found);
        Assert.Equal("alpha   needle here", viewer.LineAt(9));
        Assert.Null(viewer.Find.Status);
        Assert.True(Shows(lines, 9));
        Snapshots.Save(window, "viewer-find");

        // Far down and far to the right, in a block not read yet: the view goes there both ways.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Found?.Line == 1800 && lines.LeftOffset > 0);
        Assert.True(Shows(lines, 1800));
        double cell = (lines.MaxLeftOffset + lines.TextWidth - 12) / viewer.MaxLineLength;
        Assert.InRange(FarColumn * cell, lines.LeftOffset, lines.LeftOffset + lines.TextWidth - (6 * cell));
        Snapshots.Save(window, "viewer-find-far");

        // Two on one line, the second in another case; then back at the line's start.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Found is { Line: 2499, RawStart: 7 });
        Assert.Equal(0, lines.LeftOffset);
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Found is { Line: 2499, RawStart: 18 });
        Assert.Null(viewer.Find.Status);

        // Past the last one: round from the start, and it says so.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Found?.Line == 9);
        Assert.Equal(viewer.Strings.ViewerFindWrappedStart, viewer.Find.Status);
        Assert.False(viewer.Find.IsWarning);
        Assert.True(Shows(lines, 9));

        // Shift+Enter goes back: round from the end.
        Press(window, PhysicalKey.Enter, RawInputModifiers.Shift);
        await WindowHarness.Until(() => viewer.Found is { Line: 2499, RawStart: 18 });
        Assert.Equal(viewer.Strings.ViewerFindWrappedEnd, viewer.Find.Status);
        Press(window, PhysicalKey.Enter, RawInputModifiers.Shift);
        await WindowHarness.Until(() => viewer.Found is { Line: 2499, RawStart: 7 });

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task WhatIsTypedInTheBoxIsTextAndNeverScrollsTheFile() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ViewerWindow window, TextViewerViewModel viewer) = await ViewAsync(harness, "find.txt");
        TextLinesView lines = window.FindControl<TextLinesView>("Lines")!;

        Press(window, PhysicalKey.F, RawInputModifiers.Control);
        Assert.True(viewer.Find.IsOpen);
        Press(window, PhysicalKey.A);
        window.KeyTextInput("a");
        Press(window, PhysicalKey.Space);
        window.KeyTextInput(" ");
        Press(window, PhysicalKey.End);
        Press(window, PhysicalKey.PageDown);
        Dispatcher.UIThread.RunJobs();

        // Space pages the file down and End goes to its last line, but only when the keyboard is on the file.
        Assert.Equal("a ", viewer.Find.Text);
        Assert.Equal(0, lines.TopLine);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task EscClosesTheBarFirstAndF3IsFindNextOnlyWhileItIsOpen() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ViewerWindow window, TextViewerViewModel viewer) = await ViewAsync(harness, "find.txt");
        TextLinesView lines = window.FindControl<TextLinesView>("Lines")!;

        Press(window, PhysicalKey.F7);
        window.KeyTextInput("needle");
        Press(window, PhysicalKey.F3);
        await WindowHarness.Until(() => viewer.Found?.Line == 9);
        Press(window, PhysicalKey.F3);
        await WindowHarness.Until(() => viewer.Found?.Line == 1800);
        Press(window, PhysicalKey.F3, RawInputModifiers.Shift);
        await WindowHarness.Until(() => viewer.Found?.Line == 9);
        Assert.True(window.IsVisible);

        // Esc: the bar goes, with the match it showed; the file has the keyboard again and the window stays.
        Press(window, PhysicalKey.Escape);
        Assert.False(viewer.Find.IsOpen);
        Assert.Null(viewer.Found);
        Assert.True(window.IsVisible);
        Assert.True(lines.IsFocused);
        Press(window, PhysicalKey.PageDown);
        Assert.True(lines.TopLine > 0);

        // Opened again, the text is still there, selected: typing replaces it.
        Press(window, PhysicalKey.F7);
        Assert.Equal("needle", viewer.Find.Text);
        window.KeyTextInput("second");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("second", viewer.Find.Text);
        Press(window, PhysicalKey.Escape);

        // Without the bar F3 closes the viewer, as it opened it.
        window.KeyPressQwerty(PhysicalKey.F3, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;
        Assert.False(window.IsVisible);
    });

    [Fact]
    public Task TheChoicesAreThoseOfFindFiles() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ViewerWindow window, TextViewerViewModel viewer) = await ViewAsync(harness, "find.txt");
        FindBarViewModel find = viewer.Find;

        find.Text = "Needle";
        find.CaseSensitive = true;
        await viewer.FindAsync(forward: true);
        Assert.Equal((2499, 18), (viewer.Found!.Value.Line, viewer.Found.Value.RawStart));

        find.CaseSensitive = false;
        Assert.Null(viewer.Found);   // another question: the old answer goes
        find.Text = "lin";
        find.WholeWords = true;
        await viewer.FindAsync(forward: true);
        Assert.Null(viewer.Found);
        Assert.Equal(viewer.Strings.ViewerFindNotFound, find.Status);
        Assert.True(find.IsWarning);

        find.Text = @"^line 12\d\d$";
        find.Regex = true;
        Assert.False(find.CanMatchWholeWords);
        await viewer.FindAsync(forward: true);
        Assert.Equal((1200, 0, 9), (viewer.Found!.Value.Line, viewer.Found.Value.RawStart, viewer.Found.Value.RawLength));

        // An expression that does not parse is an answer in the bar, never an exception.
        find.Text = "(";
        await viewer.FindAsync(forward: true);
        Assert.Null(viewer.Found);
        Assert.True(find.IsWarning);
        Assert.NotNull(find.Status);
        Assert.NotEqual(viewer.Strings.ViewerFindNotFound, find.Status);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task AMatchPastWhatIsShownOfALineIsSaidNotPointedAt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (ViewerWindow window, TextViewerViewModel viewer) = await ViewAsync(harness, "find.txt");
        TextLinesView lines = window.FindControl<TextLinesView>("Lines")!;

        viewer.Find.Text = "hidden";
        await viewer.FindAsync(forward: true);

        Assert.Equal(new TextFound(2700, 5000, 6, 0, 0), viewer.Found);
        Assert.Equal(viewer.Strings.ViewerFindHidden(2701), viewer.Find.Status);
        Assert.True(viewer.Find.IsWarning);
        Assert.True(Shows(lines, 2700));

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task AMatchOnTheLastLineIsReachedBeforeTheFileIsCounted() => UiThread.Run(async () =>
    {
        var big = new StringBuilder();
        for (int i = 0; i < 299_999; i++)
        {
            big.Append("a log line of a size like most others, number ").Append(i).Append('\n');
        }

        big.Append("the last line has the needle and no line break");
        await File.WriteAllTextAsync(Path.Combine(_folder, "big.log"), big.ToString(), TestContext.Current.CancellationToken);
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "big.log")));
        TextViewerViewModel viewer = Assert.IsType<TextViewerReady>(opening.Value).Viewer;
        var window = new ViewerWindow(viewer);
        window.Show(harness.Window);
        TextLinesView lines = window.FindControl<TextLinesView>("Lines")!;

        viewer.Find.Text = "needle";
        await viewer.FindAsync(forward: true);

        // The view scrolls only within the lines it knows of: the match's line is one of them at once.
        Assert.Equal(299_999, viewer.Found!.Value.Line);
        Assert.True(viewer.LineCount >= 300_000);
        Assert.True(Shows(lines, 299_999), $"top {lines.TopLine}, known {viewer.LineCount}");
        await WindowHarness.Until(() => viewer.IsComplete);
        Assert.Equal(300_000, viewer.LineCount);
        Assert.True(Shows(lines, 299_999));

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task ClosingTheViewerEndsASearchThatIsRunning() => UiThread.Run(async () =>
    {
        var big = new StringBuilder();
        for (int i = 0; i < 300_000; i++)
        {
            big.Append("a log line of a size like most others, number ").Append(i).Append('\n');
        }

        await File.WriteAllTextAsync(Path.Combine(_folder, "big.log"), big.ToString(), TestContext.Current.CancellationToken);
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "big.log")));
        TextViewerViewModel viewer = Assert.IsType<TextViewerReady>(opening.Value).Viewer;

        viewer.Find.Text = "nowhere in this file";
        Task finding = viewer.FindAsync(forward: true);
        Assert.True(viewer.Find.IsSearching);
        await viewer.CloseAsync();
        await finding;

        Assert.Null(viewer.Found);
        Assert.False(viewer.Find.IsSearching);
    });

    [Fact]
    public Task AFileFoundByItsTextOpensOnThatText() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        harness.Window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });
        SearchWindow search = harness.Window.Search!;
        var vm = (SearchViewModel)search.DataContext!;
        vm.FindText = true;
        vm.Text = "Needle";
        vm.CaseSensitive = true;
        vm.StartOrStop();
        await vm.Settled;
        Assert.Single(vm.Results);
        vm.Selected = vm.Results[0];

        search.FocusResults();
        search.KeyPressQwerty(PhysicalKey.F3, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<ViewerWindow>().Any());

        // The bar holds what Find files searched for, with its choices, and the file shows the first match.
        ViewerWindow window = harness.Window.OwnedWindows.OfType<ViewerWindow>().Single();
        var viewer = (TextViewerViewModel)window.DataContext!;
        Assert.True(viewer.Find.IsOpen);
        Assert.Equal(("Needle", true, false, false), (viewer.Find.Text, viewer.Find.CaseSensitive, viewer.Find.WholeWords, viewer.Find.Regex));
        await WindowHarness.Until(() => viewer.Found is { Line: 2499, RawStart: 18 });
        TextLinesView lines = window.FindControl<TextLinesView>("Lines")!;
        Assert.True(Shows(lines, 2499));

        // The keyboard is on the file, not in the box: F3 goes on, the arrows scroll.
        Assert.True(lines.IsFocused);
        Press(window, PhysicalKey.F3);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindWrappedStart);
        Assert.Equal(2499, viewer.Found!.Value.Line);

        window.Close();
        await viewer.Closed;
        search.Close();
    });

    [Fact]
    public Task AFileFoundByNameOnlyOpensWithoutTheBar() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        harness.Window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });
        SearchWindow search = harness.Window.Search!;
        var vm = (SearchViewModel)search.DataContext!;
        vm.Names = "find.*";
        vm.StartOrStop();
        await vm.Settled;
        vm.Selected = Assert.Single(vm.Results);

        search.FocusResults();
        search.KeyPressQwerty(PhysicalKey.F3, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<ViewerWindow>().Any());

        ViewerWindow window = harness.Window.OwnedWindows.OfType<ViewerWindow>().Single();
        var viewer = (TextViewerViewModel)window.DataContext!;
        Assert.False(viewer.Find.IsOpen);
        Assert.Null(viewer.Found);

        window.Close();
        await viewer.Closed;
        search.Close();
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static bool Shows(TextLinesView lines, int line) => line >= lines.FirstLine && line < lines.FirstLine + (int)lines.VisibleLines;

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(ViewerWindow Window, TextViewerViewModel Viewer)> ViewAsync(WindowHarness harness, string name)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, name)));
        TextViewerViewModel viewer = Assert.IsType<TextViewerReady>(opening.Value).Viewer;
        var window = new ViewerWindow(viewer);
        window.Show(harness.Window);
        await WindowHarness.Until(() => viewer.IsComplete && viewer.LineAt(0) is not null);
        return (window, viewer);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
