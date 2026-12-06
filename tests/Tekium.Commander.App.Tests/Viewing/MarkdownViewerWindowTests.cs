using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>F3 on Markdown, with the real Markdown viewer loaded as a plugin (docs/adr/0051): drawn as the Word viewer's documents are.</summary>
public sealed class MarkdownViewerWindowTests : IDisposable
{
    private const string Readme = """
        # TekiumCommander

        A **two-panel** file manager with *plugins* and `F3` viewers.

        > [!NOTE]
        > Marks are red.

        1. Copy with F5
        2. Move with F6
           - [x] undo

        | Key | Does |
        |-----|-----:|
        | F7  | New folder |

        ```bash
        dotnet build
        ```

        ---

        See [the plan](PLAN.md).
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-md-").FullName;

    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public MarkdownViewerWindowTests() => File.WriteAllText(Path.Combine(_folder, "README.md"), Readme);

    [Fact]
    public Task F3OpensMarkdownFormattedAndEscClosesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        Select(harness.ViewModel.Left, "README.md");

        Press(harness.Window, PhysicalKey.F3);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<RichTextViewerWindow>().Any());

        RichTextViewerWindow window = harness.Window.OwnedWindows.OfType<RichTextViewerWindow>().Single();
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerViewModel>(window.DataContext);
        Assert.Equal("Markdown", viewer.FormatName);
        Render(window);

        string text = ShownText(window);
        Assert.Contains("TekiumCommander", text, StringComparison.Ordinal);
        Assert.Contains("two-panel", text, StringComparison.Ordinal);
        Assert.Contains("NOTE", text, StringComparison.Ordinal);
        Assert.Contains("New folder", text, StringComparison.Ordinal);
        Assert.Contains("dotnet build", text, StringComparison.Ordinal);
        Assert.DoesNotContain("**", text, StringComparison.Ordinal);
        Snapshots.Save(window, "viewer-markdown");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;
        Assert.Empty(harness.ViewModel.Viewers!.Open);
    });

    [Fact]
    public Task ALongCodeBlockBuildsOnlyWhatIsInView() => UiThread.Run(async () =>
    {
        // 10 000 lines in one fence: parts of the framed block are rows the list builds only when in view.
        string lines = string.Join('\n', Enumerable.Range(1, 10_000).Select(i => $"line {i}"));
        await File.WriteAllTextAsync(Path.Combine(_folder, "long.md"), $"```\n{lines}\n```\n", TestContext.Current.CancellationToken);
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "long.md")));
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerReady>(opening.Value).Viewer;
        var window = new RichTextViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);
        Assert.Contains("line 1 line 2 ", ShownText(window), StringComparison.Ordinal);   // line breaks read as spaces

        Press(window, PhysicalKey.End);
        Render(window);
        Render(window);
        Assert.Contains("line 10000", ShownText(window), StringComparison.Ordinal);
        Assert.InRange(ShownText(window).Split("line ").Length - 1, 1, 400);   // parts of 100 lines, never the whole block
        Snapshots.Save(window, "viewer-markdown-long-code");
        window.Close();
    });

    [Fact]
    public Task UnloadingTheMarkdownPluginLeavesItsViewersOpenAndItIsCollected() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "README.md")));
        RichTextViewerViewModel viewer = Assert.IsType<RichTextViewerReady>(opening.Value).Viewer;
        var window = new RichTextViewerWindow(viewer);
        window.Show(harness.Window);
        Render(window);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.viewer.markdown", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(window.IsVisible);
        opening = default;
        Collect(context);
        Assert.False(context.IsAlive, "the Markdown viewer's context (and Markdig with it) is still referenced by an open document");
        Assert.Contains("two-panel", ShownText(window), StringComparison.Ordinal);
        window.Close();
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame())
        {
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The text of every paragraph built now, in order.</summary>
    private static string ShownText(Window window)
    {
        var text = new StringBuilder();
        foreach (SelectableTextBlock block in window.GetVisualDescendants().OfType<SelectableTextBlock>())
        {
            foreach (Inline inline in block.Inlines ?? [])
            {
                text.Append(inline is Run run ? run.Text : " ");
            }

            text.Append(' ');
        }

        return text.ToString();
    }

    private static void Collect(WeakReference context)
    {
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private static void Select(PanelViewModel panel, string name)
    {
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            if (panel.Rows[i].Name == name)
            {
                panel.SelectedIndex = i;
                Dispatcher.UIThread.RunJobs();
                return;
            }
        }

        Assert.Fail($"no row '{name}'");
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
