using System.IO.Compression;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>
/// M4's acceptance on the real window: after real use (a panel went into a zip and out, went back in, and a folder was
/// copied out of it), the archives plugin unloads and its context is collected (PLAN.md §3, docs/adr/0020).
/// </summary>
public sealed class PluginUnloadTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-unload-").FullName;
    private readonly string _archive;

    public PluginUnloadTests()
    {
        _archive = Path.Combine(_folder, "a.zip");
        using (ZipArchive zip = ZipFile.Open(_archive, ZipArchiveMode.Create))
        {
            using (StreamWriter guide = new(zip.CreateEntry("docs/guide.txt", CompressionLevel.Optimal).Open()))
            {
                guide.Write(string.Concat(Enumerable.Range(0, 2000).Select(i => $"line {i}\n")));
            }

            using StreamWriter readme = new(zip.CreateEntry("readme.txt").Open());
            readme.Write("hello");
        }

        Directory.CreateDirectory(Path.Combine(_folder, "out"));
    }

    [Fact]
    public Task AfterRealUseThePluginUnloadsAndIsCollected() => UiThread.Run(async () =>
    {
        string plugins = Path.Combine(AppContext.BaseDirectory, "plugins");
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: plugins);
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        PanelViewModel left = harness.ViewModel.Left;
        await left.Completed;
        await harness.ViewModel.Right.LoadAsync(VfsPath.Local(Path.Combine(_folder, "out")));

        // In and out.
        Select(left, "a.zip");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => Names(left).Contains("docs"));
        Select(left, "docs");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => Names(left).Contains("guide.txt"));
        Press(harness.Window, PhysicalKey.Backspace);
        await WindowHarness.Until(() => Names(left).Contains("readme.txt"));
        Press(harness.Window, PhysicalKey.Backspace);
        await WindowHarness.Until(() => left.Path.Container is null && Names(left).Contains("a.zip"));

        // In again, and copy a folder out; the panel stays inside.
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => Names(left).Contains("docs"));
        Select(left, "docs");
        prompts.Targets.Enqueue(Path.Combine(_folder, "out"));
        Press(harness.Window, PhysicalKey.F5);
        await harness.Operations.Settled;
        Assert.True(File.Exists(Path.Combine(_folder, "out", "docs", "guide.txt")));

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;
        await left.Completed;

        // The panel was moved out to the archive's folder, with the cursor on it.
        Assert.Equal(VfsPath.Local(_folder), left.Path);
        Assert.Equal("a.zip", left.Rows[left.SelectedIndex].Name);
        Assert.False(harness.Catalog.TryGetArchiveScheme("a.zip", out _));

        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the archives plugin's context is still referenced after real use and unloading");
    });

    [Fact]
    public Task UnloadingWaitsForACopyOutOfTheArchiveToFinish() => UiThread.Run(async () =>
    {
        string plugins = Path.Combine(AppContext.BaseDirectory, "plugins");
        Directory.CreateDirectory(Path.Combine(_folder, "out", "docs"));
        await File.WriteAllTextAsync(Path.Combine(_folder, "out", "docs", "guide.txt"), "older", TestContext.Current.CancellationToken);
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: plugins);
        var prompts = new ScriptedPrompts { ConflictGate = new TaskCompletionSource() };
        prompts.Conflicts.Enqueue(new ConflictAnswer(ConflictAction.Overwrite, ForAll: false));
        harness.Operations.Prompts = prompts;
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        PanelViewModel left = harness.ViewModel.Left;
        await left.Completed;
        await left.LoadAsync(VfsPath.Inside(VfsPath.Local(_archive), "zip"));
        Select(left, "docs");
        prompts.Targets.Enqueue(Path.Combine(_folder, "out"));
        Press(harness.Window, PhysicalKey.F5);
        await WindowHarness.Until(() => prompts.Asked.Exists(a => a.StartsWith("conflict", StringComparison.Ordinal)));

        Task<PluginUnloadResult> unloading = harness.Plugins!.UnloadAsync("tekium.archives", harness.ViewModel);
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.False(unloading.IsCompleted);   // the copy is waiting on the user, reading from the archive
            Assert.True(harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        }
        finally
        {
            // A failure above must not leave the copy waiting: closing the window would then wait on it forever.
            prompts.ConflictGate.TrySetResult();
            await harness.Operations.Settled;
        }

        await WindowHarness.Until(() => unloading.IsCompleted);

        Assert.IsType<PluginUnloading>((await unloading).Value);
        Assert.StartsWith("line 0", await File.ReadAllTextAsync(Path.Combine(_folder, "out", "docs", "guide.txt"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string[] Names(PanelViewModel panel) => [.. panel.Rows.Select(r => r.Name)];

    private static void Select(PanelViewModel panel, string name)
    {
        int index = Array.IndexOf(Names(panel), name);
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
