using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Finding text in a formatted document, with the real Markdown viewer (docs/adr/0061).</summary>
public sealed class RichTextFindTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-rich-find-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public RichTextFindTests()
    {
        var text = new StringBuilder("# Notes\n\nThe **needle** is split by its formatting: nee*dle* too.\n\n");
        for (int i = 1; i <= 400; i++)
        {
            text.Append("Paragraph ").Append(i).Append(" says nothing much.\n\n");
        }

        text.Append("| Key | Does |\n|-----|------|\n| F7 | finds a needle in a table |\n\n");
        text.Append("The last needle.\n");
        File.WriteAllText(Path.Combine(_folder, "notes.md"), text.ToString());
    }

    [Fact]
    public Task MatchesAreCountedSteppedThroughAndShown() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (RichTextViewerWindow window, RichTextViewerViewModel viewer) = await ViewAsync(harness, "notes.md");
        ScrollViewer scroller = window.FindControl<ScrollViewer>("Scroller")!;

        Press(window, PhysicalKey.F7);
        Assert.True(viewer.Find.IsOpen);
        window.KeyTextInput("needle");
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Found is not null);

        // A run of its own, bold: found and highlighted on its own.
        Assert.Equal(viewer.Strings.ViewerFindPosition(1, 4), viewer.Find.Status);
        Render(window);
        Assert.Equal("needle", Highlighted(window));
        Snapshots.Save(window, "viewer-find-rich");

        // Across two runs ("nee" and an italic "dle"): one match, both pieces highlighted.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindPosition(2, 4));
        Render(window);
        Assert.Equal("needle", Highlighted(window));

        // Inside a table, far down: the view scrolls to it.
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindPosition(3, 4));
        Render(window);
        Assert.True(scroller.Offset.Y > 0);
        Assert.Equal("needle", Highlighted(window));
        Assert.True(Shown(window, scroller), "the paragraph with the match is not on screen");

        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindPosition(4, 4));
        Press(window, PhysicalKey.Enter);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindPositionWrappedStart(1, 4));
        Press(window, PhysicalKey.Enter, RawInputModifiers.Shift);
        await WindowHarness.Until(() => viewer.Find.Status == viewer.Strings.ViewerFindPositionWrappedEnd(4, 4));
        Render(window);
        Assert.True(Shown(window, scroller));

        // Esc: the highlight goes with the bar; the document stays open.
        Press(window, PhysicalKey.Escape);
        Render(window);
        Assert.Null(viewer.Found);
        Assert.Null(Highlighted(window));
        Assert.True(window.IsVisible);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task WhatIsTypedInTheBoxNeverZoomsNorScrolls() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (RichTextViewerWindow window, RichTextViewerViewModel viewer) = await ViewAsync(harness, "notes.md");
        ScrollViewer scroller = window.FindControl<ScrollViewer>("Scroller")!;

        Press(window, PhysicalKey.F, RawInputModifiers.Meta);
        Press(window, PhysicalKey.Equal, RawInputModifiers.Shift);
        window.KeyTextInput("+");
        Press(window, PhysicalKey.Space);
        window.KeyTextInput(" ");
        Press(window, PhysicalKey.Minus);
        window.KeyTextInput("-");

        Assert.Equal("+ -", viewer.Find.Text);
        Assert.Equal(1, window.Zoom);
        Assert.Equal(0, scroller.Offset.Y);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task NothingFoundIsSaid() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        (RichTextViewerWindow window, RichTextViewerViewModel viewer) = await ViewAsync(harness, "notes.md");

        viewer.Find.Text = "haystack";
        await viewer.FindAsync(forward: true);

        Assert.Null(viewer.Found);
        Assert.Equal(viewer.Strings.ViewerFindNotFound, viewer.Find.Status);
        Assert.True(viewer.Find.IsWarning);

        window.Close();
        await viewer.Closed;
    });

    [Fact]
    public Task AMarkdownFileFoundByItsTextOpensOnThatText() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        harness.Window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.Search is { IsVisible: true });
        SearchWindow search = harness.Window.Search!;
        var vm = (ViewModels.SearchViewModel)search.DataContext!;
        vm.FindText = true;
        vm.Text = "last needle";
        vm.StartOrStop();
        await vm.Settled;
        vm.Selected = Assert.Single(vm.Results);

        search.FocusResults();
        search.KeyPressQwerty(PhysicalKey.F3, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<RichTextViewerWindow>().Any());

        RichTextViewerWindow window = harness.Window.OwnedWindows.OfType<RichTextViewerWindow>().Single();
        var viewer = (RichTextViewerViewModel)window.DataContext!;
        Assert.Equal("last needle", viewer.Find.Text);
        await WindowHarness.Until(() => viewer.Found is not null);
        Assert.Equal(viewer.Strings.ViewerFindPosition(1, 1), viewer.Find.Status);
        Render(window);
        Assert.Equal("last needle", Highlighted(window));
        Assert.True(Shown(window, window.FindControl<ScrollViewer>("Scroller")!));

        window.Close();
        await viewer.Closed;
        search.Close();
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>The highlighted text on screen, the pieces of one match joined; null when nothing is.</summary>
    private static string? Highlighted(Window window)
    {
        var text = new StringBuilder();
        foreach (SelectableTextBlock block in window.GetVisualDescendants().OfType<SelectableTextBlock>())
        {
            foreach (Inline inline in block.Inlines ?? [])
            {
                if (inline is Run { Background: not null } run)
                {
                    text.Append(run.Text);
                }
            }
        }

        return text.Length == 0 ? null : text.ToString();
    }

    /// <summary>Whether the paragraph with the highlighted text is within the scroller's view.</summary>
    private static bool Shown(Window window, ScrollViewer scroller)
    {
        foreach (SelectableTextBlock block in window.GetVisualDescendants().OfType<SelectableTextBlock>())
        {
            if ((block.Inlines ?? []).Any(inline => inline is Run { Background: not null })
                && block.TranslatePoint(default, scroller) is { } top)
            {
                return top.Y >= -1 && top.Y + block.Bounds.Height <= scroller.Viewport.Height + 1;
            }
        }

        return false;
    }

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private async Task<(RichTextViewerWindow Window, RichTextViewerViewModel Viewer)> ViewAsync(WindowHarness harness, string name)
    {
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, name)));
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerReady>(opening.Value).Viewer;
        var window = new RichTextViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);
        return (window, viewer);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame())
        {
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }
}
