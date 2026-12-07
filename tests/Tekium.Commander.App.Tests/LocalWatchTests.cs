using System.Diagnostics;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.FileSystem;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>A panel over the real local disk and the OS watcher (docs/adr/0054): what the user sees from a terminal.</summary>
public sealed class LocalWatchTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly string _root = Directory.CreateTempSubdirectory("tekium-watch-").FullName;
    private readonly CountingProvider _provider;
    private readonly PanelViewModel _panel;

    public LocalWatchTests()
    {
        var registry = new ModuleCatalog();
        registry.Load(new LocalFileSystemModule());
        Assert.True(registry.TryGetFileSystem(VfsPath.LocalScheme, out IFileSystemProvider? local));
        _provider = new CountingProvider((IWatchableFileSystemProvider)local);
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog, Formats.Invariant());
    }

    [Fact]
    public Task TwoFilesDeletedFromATerminalLeaveThePanel() => UiThread.Run(async () =>
    {
        foreach (string name in (string[])["a.txt", "b.txt", "c.txt", "d.txt"])
        {
            await File.WriteAllTextAsync(Path.Combine(_root, name), name, TestContext.Current.CancellationToken);
        }

        await _panel.LoadAsync(VfsPath.Local(_root));
        await SettleAsync();
        Assert.Equal(5, _panel.Rows.Count);

        Remove(Path.Combine(_root, "b.txt"), Path.Combine(_root, "c.txt"));

        await EventuallyAsync(() => _panel.Rows.Count == 3);
        Assert.Equal("a.txt", _panel.Rows[1].Name);
        Assert.Equal("d.txt", _panel.Rows[2].Name);
    });

    [Fact]
    public Task OneChangeIsAFewListingsAtMost() => UiThread.Run(async () =>
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "a.txt"), "a", TestContext.Current.CancellationToken);
        await _panel.LoadAsync(VfsPath.Local(_root));
        await SettleAsync();
        int before = _provider.Listings;

        await File.WriteAllTextAsync(Path.Combine(_root, "b.txt"), "b", TestContext.Current.CancellationToken);
        await EventuallyAsync(() => _panel.Rows.Count == 3);
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        // A new watch per listing: FSEvents may report once more what happened just before it started, never forever.
        int listings = _provider.Listings - before;
        Assert.InRange(listings, 1, 2);
    });

    [Fact]
    public Task AFolderDeletedAndMadeAgainIsStillFollowed() => UiThread.Run(async () =>
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "dist")).FullName;
        await _panel.LoadAsync(VfsPath.Local(folder));
        await SettleAsync();

        // rm -rf dist && mkdir dist, faster than the panel's pause.
        Directory.Delete(folder);
        Directory.CreateDirectory(folder);
        await SettleAsync();
        Assert.Equal(VfsPath.Local(folder), _panel.Path);

        await File.WriteAllTextAsync(Path.Combine(folder, "bundle.js"), "x", TestContext.Current.CancellationToken);

        await EventuallyAsync(() => _panel.Rows.Count == 2);
    });

    [Fact]
    public Task TheFolderShownDeletedOpensTheOneAbove() => UiThread.Run(async () =>
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "gone")).FullName;
        await _panel.LoadAsync(VfsPath.Local(folder));
        await SettleAsync();

        Directory.Delete(folder);

        await EventuallyAsync(() => _panel.Path == VfsPath.Local(_root) && _panel.State.Value is PanelReady);
    });

    public void Dispose()
    {
        _panel.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>As the user did: rm in a terminal, a process other than the app.</summary>
    private static void Remove(params string[] paths)
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (string path in paths)
            {
                File.Delete(path);
            }

            return;
        }

        using Process rm = Process.Start("rm", paths)!;
        rm.WaitForExit();
        Assert.Equal(0, rm.ExitCode);
    }

    /// <summary>Until no listing has started for a while: what FSEvents replays when a watch starts is behind.</summary>
    private async Task SettleAsync()
    {
        int seen;
        do
        {
            seen = _provider.Listings;
            await Task.Delay(TimeSpan.FromMilliseconds(600), TestContext.Current.CancellationToken);
            await _panel.Followed;
        }
        while (_provider.Listings != seen);
    }

    private static async Task EventuallyAsync(Func<bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < giveUp, "The panel did not follow the change.");
            await Task.Delay(TimeSpan.FromMilliseconds(10), TestContext.Current.CancellationToken);
        }
    }
}
