using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Tests.Operations;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.App.Views;
using Tekium.Commander.Core.Diffing;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugins;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>Ctrl+Shift+D on two text files that differ: they open side by side (docs/adr/0064), with the real text viewer.</summary>
public sealed class DiffViewerWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-diff-").FullName;
    private static string Plugins => Path.Combine(AppContext.BaseDirectory, "viewer-plugins");

    public DiffViewerWindowTests()
    {
        var before = new StringBuilder();
        var after = new StringBuilder();
        for (int i = 1; i <= 200; i++)
        {
            before.Append("line ").Append(i).Append('\n');
            if (i == 50)
            {
                after.Append("line 50, changed\n");
            }
            else if (i == 120)
            {
                after.Append("a line only in after.txt\n").Append("line 120\n");
            }
            else if (i != 180)
            {
                after.Append("line ").Append(i).Append('\n');
            }
        }

        File.WriteAllText(Path.Combine(_folder, "before.txt"), before.ToString());
        File.WriteAllText(Path.Combine(_folder, "after.txt"), after.ToString());
        File.WriteAllText(Path.Combine(_folder, "unix.txt"), "one\ntwo\nthree\n");
        File.WriteAllText(Path.Combine(_folder, "windows.txt"), "one\r\ntwo\r\nthree\r\n");
        File.WriteAllBytes(Path.Combine(_folder, "a.bin"), [0x00, 0x01, 0x02, 0xFF]);
        File.WriteAllBytes(Path.Combine(_folder, "b.bin"), [0x00, 0x01, 0x03, 0xFF]);
    }

    [Fact]
    public Task TwoTextFilesThatDifferOpenSideBySide() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        Mark(harness.ViewModel.Left, "after.txt");
        Mark(harness.ViewModel.Left, "before.txt");

        PressCompare(harness.Window);
        await WindowHarness.Until(() => harness.Window.OwnedWindows.OfType<DiffViewerWindow>().Any());
        await harness.Operations.Settled;

        Assert.Empty(prompts.CompareResults);   // the window says it: no dialog besides
        DiffViewerWindow window = harness.Window.OwnedWindows.OfType<DiffViewerWindow>().Single();
        DiffViewerViewModel diff = Assert.IsType<DiffViewerViewModel>(window.DataContext);
        await WindowHarness.Until(() => !diff.IsComparing);
        Assert.Equal("after.txt", diff.Left.Name);   // the marks in the panel's order: the first on the left
        Assert.Equal("before.txt", diff.Right.Name);
        DiffRows rows = Assert.IsType<DiffRows>(diff.Rows);
        Assert.Equal(3, rows.Changes);
        Assert.Equal("3 differences", diff.StatusText);
        Assert.Null(diff.Problem);
        Assert.Equal(new DiffRow(49, 49, DiffRowKind.Changed), rows[49]);
        Assert.Equal(new DiffRow(119, -1, DiffRowKind.Deleted), rows[119]);
        Assert.Equal(new DiffRow(-1, 179, DiffRowKind.Inserted), rows[180]);
        await WindowHarness.Until(() => diff.Left.LineAt(49) is not null && diff.Right.LineAt(49) is not null);
        Assert.Equal("line 50, changed", diff.Left.LineAt(49));
        Assert.Equal("line 50", diff.Right.LineAt(49));

        var lines = window.FindControl<DiffLinesView>("Lines")!;
        await WindowHarness.Until(() => lines.FirstLine > 0);   // the first difference is brought into view
        Assert.InRange(49, lines.FirstLine, lines.FirstLine + (int)lines.VisibleLines - 1);
        Snapshots.Save(window, "viewer-diff");

        window.KeyPressQwerty(PhysicalKey.F8, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(119, lines.FirstLine, lines.FirstLine + (int)lines.VisibleLines - 1);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(180, lines.FirstLine, lines.FirstLine + (int)lines.VisibleLines - 1);
        Snapshots.Save(window, "viewer-diff-one-side");   // a line only on the left, then one only on the right
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(119, lines.FirstLine, lines.FirstLine + (int)lines.VisibleLines - 1);
        Assert.NotInRange(180, lines.FirstLine, lines.FirstLine + (int)lines.VisibleLines - 1);
        window.KeyPressQwerty(PhysicalKey.F8, RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(49, lines.FirstLine, lines.FirstLine + (int)lines.VisibleLines - 1);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await diff.Closed;
        Assert.Empty(harness.Window.OwnedWindows.OfType<DiffViewerWindow>());
        Assert.Empty(harness.ViewModel.Viewers!.Open);
    });

    [Fact]
    public Task FilesThatDifferOnlyInTheirLineBreaksSaySo() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();

        DiffViewerViewModel diff = Assert.IsType<DiffViewerViewModel>(await harness.ViewModel.Viewers!.OpenDiffAsync(Local("unix.txt"), Local("windows.txt")));
        await WindowHarness.Until(() => !diff.IsComparing);

        Assert.Equal(0, diff.Rows!.Changes);
        Assert.Equal(harness.ViewModel.Strings.DiffStatusOnlyBreaks, diff.StatusText);
        await diff.CloseAsync();
    });

    [Fact]
    public Task BinaryFilesThatDifferAreToldInTheDialog() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        Mark(harness.ViewModel.Left, "a.bin");
        Mark(harness.ViewModel.Left, "b.bin");

        PressCompare(harness.Window);
        await harness.Operations.Settled;
        await WindowHarness.Until(() => prompts.CompareResults.Count == 1);

        Assert.Equal("The files differ from offset 2 (0x2).", prompts.CompareResults[0][2]);
        Assert.Empty(harness.Window.OwnedWindows.OfType<DiffViewerWindow>());
        Assert.Empty(harness.ViewModel.Viewers!.Open);   // neither file is held: the one that opened was let go
    });

    [Fact]
    public Task UnloadingTheTextViewerClosesTheDiff() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        DiffViewerViewModel diff = (await harness.ViewModel.Viewers!.OpenDiffAsync(Local("before.txt"), Local("after.txt")))!;
        var window = new DiffViewerWindow(diff);
        window.Show(harness.Window);
        await WindowHarness.Until(() => !diff.IsComparing);

        PluginUnloadResult result = await harness.Plugins!.UnloadAsync("tekium.viewer.text", harness.ViewModel);

        WeakReference context = Assert.IsType<PluginUnloading>(result.Value).Context;
        Assert.True(diff.Closed.IsCompleted);
        Assert.False(window.IsVisible);
        Assert.Empty(harness.ViewModel.Viewers.Open);
        window = null!;
        diff = null!;
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the text viewer's context is still referenced after the diff closed and it unloaded");
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private VfsPath Local(string name) => VfsPath.Local(Path.Combine(_folder, name));

    private async Task<WindowHarness> OpenAsync()
    {
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: Plugins);
        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.Viewers.Count == ViewerPlugins.Count);
        await harness.ViewModel.Left.Completed;
        return harness;
    }

    private static void PressCompare(Avalonia.Controls.Window window)
    {
        window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        window.KeyReleaseQwerty(PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Mark(PanelViewModel panel, string name)
    {
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            if (panel.Rows[i].Name == name)
            {
                panel.SelectedIndex = i;
                panel.ToggleMarkAndMove(0);
                Dispatcher.UIThread.RunJobs();
                return;
            }
        }

        Assert.Fail($"no row '{name}'");
    }
}
