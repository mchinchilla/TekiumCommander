using System.IO.Compression;
using System.Text;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>F3 on the real window, with the real text viewer loaded as a plugin (docs/adr/0035).</summary>
public sealed class ViewerWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-viewer-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public ViewerWindowTests()
    {
        var text = new StringBuilder();
        for (int i = 1; i <= 5000; i++)
        {
            text.Append("línea ").Append(i).Append("\tfin\n");
        }

        File.WriteAllText(Path.Combine(_folder, "notes.cs"), text.ToString());
        File.WriteAllBytes(Path.Combine(_folder, "blob.bin"), [0x00, 0x01, 0x02, 0xFF, 0x00, 0x10]);
        using (ZipArchive zip = ZipFile.Open(Path.Combine(_folder, "a.zip"), ZipArchiveMode.Create))
        {
            using StreamWriter inside = new(zip.CreateEntry("inside.txt", CompressionLevel.Optimal).Open());
            inside.Write(text.ToString());
        }

        Directory.CreateDirectory(Path.Combine(_folder, "sub"));
    }

    [Fact]
    public Task F3OpensTheFileUnderTheCursorAndEscClosesIt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        PanelViewModel left = harness.ViewModel.Left;
        Select(left, "notes.cs");

        Press(harness.Window, PhysicalKey.F3);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<ViewerWindow>().Any());

        ViewerWindow window = harness.Window.OwnedWindows.OfType<ViewerWindow>().Single();
        TextViewerViewModel viewer = Assert.IsType<TextViewerViewModel>(window.DataContext);
        Assert.Equal("notes.cs", viewer.Name);
        Assert.Equal("UTF-8", viewer.EncodingName);
        await WindowHarness.Until(() => viewer.IsComplete && viewer.LineAt(4999) is not null);
        Assert.Equal(5000, viewer.LineCount);
        Assert.Equal("línea 1 fin", viewer.LineAt(0));       // the tab goes to the next stop of 4: column 8
        Assert.Equal("línea 10    fin", viewer.LineAt(9));   // 8 columns: the next stop is 12
        Assert.Equal("línea 5000  fin", viewer.LineAt(4999));
        Snapshots.Save(window, "viewer-text");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);   // closes on the press: no window to release on
        Dispatcher.UIThread.RunJobs();
        await viewer.Closed;

        Assert.Empty(harness.Window.OwnedWindows.OfType<ViewerWindow>());
        Assert.Empty(harness.ViewModel.Viewers!.Open);
    });

    [Fact]
    public Task CopyingThroughThePluginKeepsTabsAndLeavesNoCarriageReturn() => UiThread.Run(async () =>
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, "dos.txt"), "a\tb\r\n\r\nlast\r\n", TestContext.Current.CancellationToken);
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "dos.txt")));
        TextViewerViewModel viewer = Assert.IsType<TextViewerReady>(opening.Value).Viewer;

        viewer.SelectAll();

        Assert.Equal(string.Join(Environment.NewLine, "a\tb", "", "last"), await viewer.CopyAsync());
        await viewer.CloseAsync();
    });

    [Fact]
    public Task F3OnAFolderDoesNothing() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        Select(harness.ViewModel.Left, "sub");

        Press(harness.Window, PhysicalKey.F3);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(harness.ViewModel.Viewers!.Open);
        Assert.Empty(harness.Window.OwnedWindows);
    });

    [Fact]
    public Task ABinaryFileHasNoViewer() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();

        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "blob.bin")));

        Assert.Equal(new ViewerProblem(harness.ViewModel.Strings.ViewerNoViewer), opening.Value);
    });

    [Fact]
    public Task UnloadingThePluginClosesItsViewersAndItIsCollected() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "notes.cs")));
        TextViewerViewModel viewer = Assert.IsType<TextViewerReady>(opening.Value).Viewer;
        var window = new ViewerWindow(viewer);
        window.Show(harness.Window);
        await WindowHarness.Until(() => viewer.LineAt(0) is not null);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.viewer.text", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(viewer.Closed.IsCompleted);
        Assert.False(window.IsVisible);
        Assert.Empty(harness.ViewModel.Viewers.Open);
        Assert.DoesNotContain(harness.Catalog.Viewers, registered => registered.ModuleId == "tekium.viewer.text");
        window = null!;
        viewer = null!;
        opening = default;
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the text viewer's context is still referenced after its viewer closed and it unloaded");
    });

    [Fact]
    public Task ALargeFileShowsBeforeItIsIndexed() => UiThread.Run(async () =>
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

        // Indexing runs off the UI thread: the window is back before the file is counted.
        Assert.False(viewer.IsComplete);
        await WindowHarness.Until(() => viewer.IsComplete);
        Assert.Equal(300_000, viewer.LineCount);
        await viewer.CloseAsync();
    });

    [Fact]
    public Task UnloadingTheArchivesPluginClosesAViewerOfAFileInsideAZip() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        harness.Catalog.TryGetArchiveScheme("a.zip", out string? scheme);
        VfsPath inside = new VfsPath(scheme!, "/inside.txt") with { Container = new VfsContainer(VfsPath.Local(Path.Combine(_folder, "a.zip"))) };
        ViewerOpening opening = await harness.ViewModel.Viewers!.OpenAsync(inside);
        TextViewerViewModel viewer = Assert.IsType<TextViewerReady>(opening.Value).Viewer;
        await WindowHarness.Until(() => viewer.LineAt(4000) is not null);
        Assert.Equal("línea 4001  fin", viewer.LineAt(4000));

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;

        Assert.True(viewer.Closed.IsCompleted);
        Assert.Empty(harness.ViewModel.Viewers.Open);
        viewer = null!;
        opening = default;
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the archives plugin's context is still referenced after the viewer of a file inside a zip closed");
    });

    [Fact]
    public Task AViewerOpensTheFileOffTheUiThread() => UiThread.Run(async () =>
    {
        // A local read completes at once, so nothing but the view model keeps a viewer that reads the whole file off it.
        using WindowHarness harness = await OpenAsync();
        var viewer = new ThreadRecordingViewer();
        harness.Catalog.Load(new ThreadRecordingModule(viewer));

        await harness.ViewModel.Viewers!.OpenAsync(VfsPath.Local(Path.Combine(_folder, "notes.cs")));

        Assert.NotNull(viewer.OpenedOnUiThread);
        Assert.False(viewer.OpenedOnUiThread);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Sure of every file, and opens none: it only notes where it was asked to.</summary>
    private sealed class ThreadRecordingViewer : Abstractions.Viewing.IFileViewer
    {
        public bool? OpenedOnUiThread { get; private set; }

        public Abstractions.Viewing.ViewerMatch Match(Abstractions.Viewing.ViewerProbe probe) => new Abstractions.Viewing.Matched(100);

        public ValueTask<Abstractions.Viewing.OpenViewResult> OpenAsync(Abstractions.Viewing.ViewerSource source, CancellationToken cancellationToken)
        {
            OpenedOnUiThread = Dispatcher.UIThread.CheckAccess();
            return ValueTask.FromResult<Abstractions.Viewing.OpenViewResult>(new Abstractions.Files.NotAFile(source.Path));
        }
    }

    private sealed class ThreadRecordingModule(ThreadRecordingViewer viewer) : Abstractions.Modules.ITekiumModule
    {
        public string Id => "test.thread";

        public void Register(Abstractions.Modules.IModuleRegistry registry) => registry.AddViewer(viewer);
    }

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private static void Select(PanelViewModel panel, string name)
    {
        int index = -1;
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            if (panel.Rows[i].Name == name)
            {
                index = i;
                break;
            }
        }

        Assert.True(index >= 0, $"no row '{name}'");
        panel.SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Avalonia.Controls.Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
