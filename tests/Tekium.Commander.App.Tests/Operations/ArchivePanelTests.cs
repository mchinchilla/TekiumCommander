using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Plugin.Archives;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>
/// M4 on the real window and disk: Enter opens a zip as a folder, Backspace leaves it with the cursor on it, and
/// nothing is ever written inside it; each refusal says so before asking anything (docs/adr/0016, 0017).
/// </summary>
public sealed class ArchivePanelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-archive-ui-").FullName;
    private readonly string _archive;

    public ArchivePanelTests()
    {
        _archive = Path.Combine(_folder, "a.zip");
        using (ZipArchive zip = ZipFile.Open(_archive, ZipArchiveMode.Create))
        {
            Write(zip, "docs/guide.txt", "guide");
            Write(zip, "readme.txt", "hello");
        }

        Directory.CreateDirectory(Path.Combine(_folder, "out"));
        File.WriteAllText(Path.Combine(_folder, "plain.txt"), "plain");
    }

    [Fact]
    public Task EnterOpensAZipAndBackspaceLeavesItOnTheArchive() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        PanelViewModel left = harness.ViewModel.Left;

        Select(left, "a.zip");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => left.Path.Container is not null && Names(left).Contains("readme.txt"));

        Assert.Equal(VfsPath.Inside(VfsPath.Local(_archive), "zip"), left.Path);
        Assert.Equal(_archive, left.Location);
        Assert.Equal(["..", "docs", "readme.txt"], Names(left));

        Select(left, "docs");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => Names(left).Contains("guide.txt"));
        Assert.Equal(Path.Join(_archive, "docs"), left.Location);   // the disk's separator throughout

        Press(harness.Window, PhysicalKey.Backspace);
        await WindowHarness.Until(() => left.Path.Path == "/" && Names(left).Contains("readme.txt"));
        Press(harness.Window, PhysicalKey.Backspace);
        await WindowHarness.Until(() => left.Path == VfsPath.Local(_folder) && Names(left).Contains("plain.txt"));

        Assert.Equal("a.zip", left.Rows[left.SelectedIndex].Name);
    });

    [Fact]
    public Task EnterOpensATarToo() => UiThread.Run(async () =>
    {
        CreateTar();
        using WindowHarness harness = await OpenAsync();
        PanelViewModel left = harness.ViewModel.Left;

        Select(left, "b.tar");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => Names(left).Contains("inside"));

        Assert.Equal("tar", left.Path.Scheme);
        Assert.Equal(["..", "inside"], Names(left));
    });

    /// <summary>A local file that is not an archive goes to the application the system associates with it (docs/adr/0048).</summary>
    [Fact]
    public Task EnterOnAFileThatIsNotAnArchiveOpensItInItsApplication() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var launched = new List<string>();
        harness.Window.LaunchFile = path =>
        {
            launched.Add(path);
            return Task.FromResult(true);
        };
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        PanelViewModel left = harness.ViewModel.Left;

        Select(left, "plain.txt");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => launched.Count == 1);
        await left.Completed;

        Assert.Equal([Path.Combine(_folder, "plain.txt")], launched);
        Assert.Equal(VfsPath.Local(_folder), left.Path);
        Assert.Empty(prompts.Reports);
    });

    [Fact]
    public Task DoubleClickingAFileOpensItInItsApplication() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var launched = new List<string>();
        harness.Window.LaunchFile = path =>
        {
            launched.Add(path);
            return Task.FromResult(true);
        };
        PanelViewModel left = harness.ViewModel.Left;
        Select(left, "plain.txt");
        ListBoxItem row = harness.Window.GetVisualDescendants()
            .OfType<ListBoxItem>()
            .First(item => item.DataContext is FileRow { Name: "plain.txt" });
        Point centre = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), harness.Window) ?? default;

        harness.Window.MouseDown(centre, MouseButton.Left);
        harness.Window.MouseUp(centre, MouseButton.Left);
        harness.Window.MouseDown(centre, MouseButton.Left);
        harness.Window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await WindowHarness.Until(() => launched.Count == 1);

        Assert.Equal([Path.Combine(_folder, "plain.txt")], launched);
    });

    [Fact]
    public Task AFileTheSystemCannotOpenIsReported() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        harness.Window.LaunchFile = _ => Task.FromResult(false);
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        PanelViewModel left = harness.ViewModel.Left;
        Strings strings = harness.ViewModel.Format.Strings;

        Select(left, "plain.txt");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => prompts.Reports.Count == 1);

        Assert.Equal([[strings.RefuseOpenFailed(Path.Combine(_folder, "plain.txt"))]], prompts.Reports);
    });

    [Fact]
    public Task AFileInsideAnArchiveIsNotHandedToTheSystem() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var launched = new List<string>();
        harness.Window.LaunchFile = path =>
        {
            launched.Add(path);
            return Task.FromResult(true);
        };
        PanelViewModel left = harness.ViewModel.Left;
        await left.LoadAsync(VfsPath.Inside(VfsPath.Local(_archive), "zip"));

        Select(left, "readme.txt");
        Press(harness.Window, PhysicalKey.Enter);
        await left.Completed;

        Assert.Empty(launched);
        Assert.Equal("readme.txt", left.Rows[left.SelectedIndex].Name);
    });

    [Fact]
    public Task InsideAZipNothingIsCreatedDeletedOrMovedAndTheUserIsToldFirst() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        PanelViewModel left = harness.ViewModel.Left;
        Strings strings = harness.ViewModel.Format.Strings;
        await left.LoadAsync(VfsPath.Inside(VfsPath.Local(_archive), "zip"));
        Select(left, "readme.txt");
        long before = new FileInfo(_archive).Length;

        Press(harness.Window, PhysicalKey.F7);
        Press(harness.Window, PhysicalKey.F8);
        Press(harness.Window, PhysicalKey.F8, RawInputModifiers.Shift);
        Press(harness.Window, PhysicalKey.F6);
        await harness.Operations.Settled;

        Assert.Empty(prompts.Asked);   // no name, confirmation or target was asked for
        Assert.Equal(
            [[strings.RefuseReadOnlyHere], [strings.RefuseReadOnlyHere], [strings.RefuseReadOnlyHere], [strings.RefuseReadOnlyMove]],
            prompts.Reports);
        Assert.Equal(before, new FileInfo(_archive).Length);
        Assert.Contains("readme.txt", Names(left));
    });

    [Fact]
    public Task F5CopiesOutOfAZip() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        PanelViewModel left = harness.ViewModel.Left;
        await left.LoadAsync(VfsPath.Inside(VfsPath.Local(_archive), "zip"));
        await harness.ViewModel.Right.LoadAsync(VfsPath.Local(Path.Combine(_folder, "out")));
        Select(left, "docs");
        prompts.Targets.Enqueue(Path.Combine(_folder, "out"));

        Press(harness.Window, PhysicalKey.F5);
        await harness.Operations.Settled;

        Assert.Equal("guide", await File.ReadAllTextAsync(Path.Combine(_folder, "out", "docs", "guide.txt"), TestContext.Current.CancellationToken));
        Assert.Empty(prompts.Reports);
    });

    [Fact]
    public Task AZipAsTheTargetIsAProblemInThePromptNotAFailureLater() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        Strings strings = harness.ViewModel.Format.Strings;
        await harness.ViewModel.Right.LoadAsync(VfsPath.Inside(VfsPath.Local(_archive), "zip"));
        long before = new FileInfo(_archive).Length;
        Select(harness.ViewModel.Left, "plain.txt");
        prompts.Targets.Enqueue(Path.Join(_archive, "docs"));
        prompts.Targets.Enqueue(null);

        Press(harness.Window, PhysicalKey.F5);
        await harness.Operations.Settled;

        Assert.Equal(
            [$"target Copy 1 {_archive}", $"target Copy 1 {_archive} {strings.DialogTargetReadOnly(Path.Join(_archive, "docs"))}"],
            prompts.Asked);
        Assert.Equal(before, new FileInfo(_archive).Length);
    });

    [Fact]
    public Task AltF5PacksIntoTheOtherPanelSuggestingAZipNamedAfterTheFile() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        string output = Path.Combine(_folder, "out");
        await harness.ViewModel.Right.LoadAsync(VfsPath.Local(output));
        Select(harness.ViewModel.Left, "plain.txt");
        prompts.PackTargets.Enqueue(Path.Combine(output, "plain.tar.gz"));

        Press(harness.Window, PhysicalKey.F5, RawInputModifiers.Alt);
        await harness.Operations.Settled;

        Assert.Equal([$"pack 1 {Path.Combine(output, "plain.zip")} .zip"], prompts.Asked);
        Assert.Empty(prompts.Reports);
        await using FileStream file = File.OpenRead(Path.Combine(output, "plain.tar.gz"));
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await using var tar = new System.Formats.Tar.TarReader(gzip);
        Assert.Equal("plain.txt", (await tar.GetNextEntryAsync(cancellationToken: TestContext.Current.CancellationToken))?.Name);
        Assert.Contains("plain.tar.gz", Names(harness.ViewModel.Right));
    });

    [Fact]
    public Task AnArchiveNameNoPackerWritesIsAProblemInThePrompt() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        Strings strings = harness.ViewModel.Format.Strings;
        string output = Path.Combine(_folder, "out");
        await harness.ViewModel.Right.LoadAsync(VfsPath.Local(output));
        Select(harness.ViewModel.Left, "plain.txt");
        string rar = Path.Combine(output, "plain.rar");
        prompts.PackTargets.Enqueue(rar);
        prompts.PackTargets.Enqueue(null);

        Press(harness.Window, PhysicalKey.F5, RawInputModifiers.Alt);
        await harness.Operations.Settled;

        Assert.Equal($"pack 1 {rar} .zip {strings.DialogPackUnknownFormat(rar)}", prompts.Asked[1]);
        Assert.Empty(Directory.GetFileSystemEntries(output));
    });

    [Fact]
    public Task AltF9UnpacksIntoAFolderNamedAfterTheArchive() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        string output = Path.Combine(_folder, "out");
        await harness.ViewModel.Right.LoadAsync(VfsPath.Local(output));
        Select(harness.ViewModel.Left, "a.zip");
        prompts.UnpackTargets.Enqueue(new UnpackChoice(output, FolderPerArchive: true));

        Press(harness.Window, PhysicalKey.F9, RawInputModifiers.Alt);
        await harness.Operations.Settled;

        Assert.Equal([$"unpack 1 {output} True"], prompts.Asked);
        Assert.Equal("guide", await File.ReadAllTextAsync(Path.Combine(output, "a", "docs", "guide.txt"), TestContext.Current.CancellationToken));
        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(output, "a", "readme.txt"), TestContext.Current.CancellationToken));
        Assert.Contains("a", Names(harness.ViewModel.Right));
    });

    [Fact]
    public Task UnpackingOrTestingWhatIsNoArchiveSaysSoWithoutAsking() => UiThread.Run(async () =>
    {
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        Strings strings = harness.ViewModel.Format.Strings;
        Select(harness.ViewModel.Left, "plain.txt");

        Press(harness.Window, PhysicalKey.F9, RawInputModifiers.Alt);
        Press(harness.Window, PhysicalKey.F9, RawInputModifiers.Alt | RawInputModifiers.Shift);
        await harness.Operations.Settled;

        Assert.Empty(prompts.Asked);
        Assert.Equal([[strings.RefuseNoArchives], [strings.RefuseNoArchives]], prompts.Reports);
    });

    [Fact]
    public Task AltShiftF9SaysASoundArchiveIsSoundAndADamagedOneIsNot() => UiThread.Run(async () =>
    {
        string damaged = CreateDamagedZip();
        using WindowHarness harness = await OpenAsync();
        var prompts = new ScriptedPrompts();
        harness.Operations.Prompts = prompts;
        Strings strings = harness.ViewModel.Format.Strings;

        Select(harness.ViewModel.Left, "a.zip");
        Press(harness.Window, PhysicalKey.F9, RawInputModifiers.Alt | RawInputModifiers.Shift);
        await harness.Operations.Settled;
        Select(harness.ViewModel.Left, "bad.zip");
        Press(harness.Window, PhysicalKey.F9, RawInputModifiers.Alt | RawInputModifiers.Shift);
        await harness.Operations.Settled;

        Assert.Equal([strings.ReportTestClean(2)], prompts.TestResults[0]);
        Assert.Equal(strings.ReportFailed(1), prompts.TestResults[1][0]);
        Assert.Equal(strings.ReportLine(Path.Join(damaged, "big.txt"), strings.ErrorUnreadableDamaged), prompts.TestResults[1][1]);
    });

    [Fact]
    public Task TheWindowLoadsThePluginsAfterOpeningAndEnterThenOpensAZip() => UiThread.Run(async () =>
    {
        string plugins = Path.Combine(AppContext.BaseDirectory, "plugins");
        using var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), plugins: plugins);
        Assert.False(harness.Catalog.TryGetArchiveScheme("a.zip", out _));   // nothing before the window is up

        await harness.ShowAsync();
        await WindowHarness.Until(() => harness.Catalog.TryGetArchiveScheme("a.zip", out _));
        PanelViewModel left = harness.ViewModel.Left;
        await left.Completed;
        Select(left, "a.zip");
        Press(harness.Window, PhysicalKey.Enter);
        await WindowHarness.Until(() => Names(left).Contains("readme.txt"));

        Assert.Equal(["..", "docs", "readme.txt"], Names(left));
        Assert.Contains("tekium.archives", harness.Catalog.ModuleIds);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A zip whose one entry has a byte changed inside its compressed data. Synchronous: setup.</summary>
    private string CreateDamagedZip()
    {
        string damaged = Path.Combine(_folder, "bad.zip");
        using (ZipArchive zip = ZipFile.Open(damaged, ZipArchiveMode.Create))
        {
            Write(zip, "big.txt", string.Concat(Enumerable.Range(0, 20_000).Select(i => $"line {i}\n")));
        }

        byte[] bytes = File.ReadAllBytes(damaged);
        bytes[200] ^= 0x55;
        File.WriteAllBytes(damaged, bytes);
        return damaged;
    }

    /// <summary>Synchronous: setup, not the code under test.</summary>
    private void CreateTar()
    {
        string tree = Path.Combine(_folder, "tree");
        Directory.CreateDirectory(Path.Combine(tree, "inside"));
        File.WriteAllText(Path.Combine(tree, "inside", "t.txt"), "tee");
        System.Formats.Tar.TarFile.CreateFromDirectory(tree, Path.Combine(_folder, "b.tar"), includeBaseDirectory: false);
    }

    private async Task<WindowHarness> OpenAsync()
    {
#pragma warning disable CA2000 // The harness owns the module from here, and disposes it with the window.
        var harness = new WindowHarness(new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs()), VfsPath.Local(_folder), modules: [new ArchivesModule()]);
#pragma warning restore CA2000
        await harness.ShowAsync();
        await harness.ViewModel.Left.Completed;
        await harness.ViewModel.Right.Completed;
        return harness;
    }

    private static string[] Names(PanelViewModel panel) => [.. panel.Rows.Select(r => r.Name)];

    private static void Select(PanelViewModel panel, string name)
    {
        int index = Array.IndexOf(Names(panel), name);
        Assert.True(index >= 0, $"no row '{name}'");
        panel.SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Avalonia.Controls.Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        if (window.IsVisible)
        {
            window.KeyReleaseQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        using StreamWriter writer = new(zip.CreateEntry(name).Open());
        writer.Write(content);
    }
}
