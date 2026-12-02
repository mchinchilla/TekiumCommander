using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.FileSystem;
using Xunit;

namespace Tekium.Commander.Plugins.Tests;

/// <summary>The real archives plugin, loaded from its folder as the app loads it (docs/adr/0015, 0017).</summary>
public sealed class ArchivesPluginTests : IDisposable
{
    private static readonly string Archives = Path.Combine(AppContext.BaseDirectory, "plugins", "archives");
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-archives-plugin-").FullName;

    [Fact]
    public void ItShipsWithoutItsOwnCopyOfTheContract() =>
        Assert.False(File.Exists(Path.Combine(Archives, "Tekium.Commander.Abstractions.dll")));

    [Fact]
    public void AZipIsReadThroughTheLoadedPluginAndThePluginIsCollectedAfterUnloading()
    {
        string archive = Path.Combine(_folder, "a.zip");
        WriteArchive(archive);
        var catalog = new ModuleCatalog();
        catalog.Load(new LocalFileSystemModule());
        var host = new PluginHost(catalog);

        WeakReference context = LoadReadAndUnload(host, catalog, archive);
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the archives plugin's load context is still referenced after unloading");
        Assert.False(catalog.TryGetFileSystem("zip", out _));
        Assert.False(catalog.TryGetArchiveScheme("a.zip", out _));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Out of line, and synchronous (local reads complete inline): nothing here may outlive the call.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadReadAndUnload(PluginHost host, ModuleCatalog catalog, string archive)
    {
        Assert.Equal(new PluginLoaded("tekium.archives"), host.Load(Archives).Value);
        Assert.True(catalog.TryGetArchiveScheme("a.zip", out string? scheme));
        Assert.True(catalog.TryGetFileSystem(scheme, out IFileSystemProvider? zip));
        VfsPath root = VfsPath.Inside(VfsPath.Local(archive), scheme);

        using (DirectoryListing listing = Assert.IsType<Listed>(Completed(zip.ListAsync(root, CancellationToken.None)).Value).Listing)
        {
            Assert.Equal(["docs", "readme.txt"], Enumerable.Range(0, listing.Count).Select(listing.GetName).Order(StringComparer.Ordinal));
        }

        Assert.Equal(Text, Read(zip, root with { Path = "/docs/guide.txt" }));
        return Assert.IsType<PluginUnloading>(host.UnloadAsync("tekium.archives").GetAwaiter().GetResult().Value).Context;
    }

    private static readonly string Text = string.Concat(Enumerable.Range(0, 2000).Select(i => $"line {i}\n"));

    private static string Read(IFileSystemProvider provider, VfsPath path)
    {
        IReadHandle handle = Assert.IsType<Opened>(Completed(provider.OpenReadAsync(path, CancellationToken.None)).Value).Handle;
        try
        {
            using var content = new MemoryStream();
            byte[] buffer = new byte[4096];
            while (Assert.IsType<BytesRead>(Completed(handle.ReadAsync(buffer, CancellationToken.None)).Value).Count is var count and > 0)
            {
                content.Write(buffer, 0, count);
            }

            return Encoding.UTF8.GetString(content.ToArray());
        }
        finally
        {
            Assert.True(handle.DisposeAsync().AsTask().IsCompletedSuccessfully);
        }
    }

    private static T Completed<T>(ValueTask<T> pending)
    {
        Task<T> task = pending.AsTask();
        Assert.True(task.IsCompletedSuccessfully, "a local read was expected to complete inline");
        return task.Result;
    }

    private static void WriteArchive(string path)
    {
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (StreamWriter readme = new(zip.CreateEntry("readme.txt").Open()))
        {
            readme.Write("hello");
        }

        using StreamWriter guide = new(zip.CreateEntry("docs/guide.txt", CompressionLevel.Optimal).Open());
        guide.Write(Text);
    }
}
