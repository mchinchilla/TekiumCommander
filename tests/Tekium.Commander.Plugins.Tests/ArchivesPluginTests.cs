using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Packing;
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

    [Theory]
    [InlineData("a.tar.gz")]
    [InlineData("a.tar.bz2")]   // compressed and read back on the plugin's own threads (docs/adr/0043)
    public void APackedTarIsReadBackThroughTheLoadedPluginAndThePluginIsCollectedAfterUnloading(string name)
    {
        string source = Path.Combine(_folder, "guide.txt");
        File.WriteAllText(source, Text);
        string archive = Path.Combine(_folder, name);
        var catalog = new ModuleCatalog();
        catalog.Load(new LocalFileSystemModule());
        var host = new PluginHost(catalog);

        WeakReference context = LoadPackReadAndUnload(host, catalog, source, archive);
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the archives plugin's load context is still referenced after packing and unloading");
        Assert.Empty(catalog.Packers);
        Assert.False(catalog.TryGetArchiveScheme(name, out _));
    }

    /// <summary>
    /// Through the compression library (docs/adr/0043): each provider keeps a thread and an open archive between
    /// reads, and leaves one of them halfway through a file; unloading must end and release all of it.
    /// </summary>
    [Fact]
    public void A7zAndASolidRarAreReadThroughTheLoadedPluginAndThePluginIsCollectedAfterUnloading()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new LocalFileSystemModule());
        var host = new PluginHost(catalog);

        WeakReference context = LoadReadLibraryArchivesAndUnload(host, catalog);
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the archives plugin's load context is still referenced after reading 7z and RAR and unloading");
        Assert.False(catalog.TryGetFileSystem("7z", out _));
        Assert.False(catalog.TryGetFileSystem("rar", out _));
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

    /// <summary>
    /// Packs with the plugin's packer, then reads the entry back through its tar.gz provider, which keeps an idle
    /// inflater: unloading must release both. Out of line: nothing here may outlive the call.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadPackReadAndUnload(PluginHost host, ModuleCatalog catalog, string source, string archive)
    {
        Assert.Equal(new PluginLoaded("tekium.archives"), host.Load(Archives).Value);
        string name = Path.GetFileName(archive);
        Assert.True(catalog.TryGetPacker(name, out IArchivePacker? packer));
        Assert.True(catalog.TryGetFileSystem(VfsPath.LocalScheme, out IFileSystemProvider? local));
        var disk = (IWritableFileSystemProvider)local;

        IWriteHandle output = Assert.IsType<FileCreated>(disk.CreateFileAsync(VfsPath.Local(archive), CancellationToken.None).AsTask().GetAwaiter().GetResult().Value).Handle;
        IReadHandle content = Assert.IsType<Opened>(disk.OpenReadAsync(VfsPath.Local(source), CancellationToken.None).AsTask().GetAwaiter().GetResult().Value).Handle;
        IArchiveWriter writer = packer.Create(output);
        long size = new FileInfo(source).Length;
        Assert.IsType<Packed>(writer.AddFileAsync(new PackEntry("guide.txt", size, 0, null), content, CancellationToken.None).AsTask().GetAwaiter().GetResult().Value);
        Assert.IsType<Packed>(writer.FinishAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult().Value);
        writer.DisposeAsync().AsTask().GetAwaiter().GetResult();
        content.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Assert.IsType<Committed>(output.CommitAsync(new EntrySnapshot(VfsPath.Local(archive), FileEntryKind.File, FileEntryAttributes.None, 0, DateTime.UtcNow.Ticks, null, null), CancellationToken.None).AsTask().GetAwaiter().GetResult().Value);
        output.DisposeAsync().AsTask().GetAwaiter().GetResult();

        Assert.True(catalog.TryGetArchiveScheme(name, out string? scheme));
        Assert.True(catalog.TryGetFileSystem(scheme, out IFileSystemProvider? reader));
        Assert.Equal(Text, ReadAll(reader, VfsPath.Inside(VfsPath.Local(archive), scheme) with { Path = "/guide.txt" }));
        return Assert.IsType<PluginUnloading>(host.UnloadAsync("tekium.archives").GetAwaiter().GetResult().Value).Context;
    }

    /// <summary>Out of line: nothing here may outlive the call.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadReadLibraryArchivesAndUnload(PluginHost host, ModuleCatalog catalog)
    {
        Assert.Equal(new PluginLoaded("tekium.archives"), host.Load(Archives).Value);
        foreach (string name in (string[])["7Zip.solid.7z", "Rar5.solid.rar"])
        {
            string archive = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
            Assert.True(catalog.TryGetArchiveScheme(name, out string? scheme));
            Assert.True(catalog.TryGetFileSystem(scheme, out IFileSystemProvider? reader));
            VfsPath root = VfsPath.Inside(VfsPath.Local(archive), scheme);

            Assert.Equal(15498, ReadAll(reader, root with { Path = "/тест.txt" }).Length);

            // Left open halfway: the session it holds is the module's to release.
            IReadHandle half = Assert.IsType<Opened>(reader.OpenReadAsync(root with { Path = "/jpg/test.jpg" }, CancellationToken.None).AsTask().GetAwaiter().GetResult().Value).Handle;
            Assert.IsType<BytesRead>(half.ReadAsync(new byte[1000], CancellationToken.None).AsTask().GetAwaiter().GetResult().Value);
            half.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        return Assert.IsType<PluginUnloading>(host.UnloadAsync("tekium.archives").GetAwaiter().GetResult().Value).Context;
    }

    /// <summary>Like <see cref="Read"/>, waiting for reads that do not complete inline: decoding may not.</summary>
    private static string ReadAll(IFileSystemProvider provider, VfsPath path)
    {
        IReadHandle handle = Assert.IsType<Opened>(provider.OpenReadAsync(path, CancellationToken.None).AsTask().GetAwaiter().GetResult().Value).Handle;
        try
        {
            using var content = new MemoryStream();
            byte[] buffer = new byte[4096];
            while (Assert.IsType<BytesRead>(handle.ReadAsync(buffer, CancellationToken.None).AsTask().GetAwaiter().GetResult().Value).Count is var count and > 0)
            {
                content.Write(buffer, 0, count);
            }

            return Encoding.UTF8.GetString(content.ToArray());
        }
        finally
        {
            handle.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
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
