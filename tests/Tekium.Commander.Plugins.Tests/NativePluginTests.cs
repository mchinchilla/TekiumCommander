using System.Runtime.CompilerServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugins.Tests;

/// <summary>
/// A plugin carrying a native library (PDFium, docs/adr/0037): it resolves through the plugin's own .deps.json, draws,
/// unloads, is collected, and loads and draws again.
/// </summary>
public sealed class NativePluginTests : IDisposable
{
    private static readonly string Pdf = Path.Combine(AppContext.BaseDirectory, "plugins", "pdf-viewer");
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-native-").FullName;

    [Fact]
    public async Task ThePdfPluginDrawsUnloadsAndDrawsAgain()
    {
        string file = Path.Combine(_folder, "a.pdf");
        await File.WriteAllBytesAsync(file, PdfBytes.Pages((200, 100, 0)), TestContext.Current.CancellationToken);
        var catalog = new ModuleCatalog();
        catalog.Load(new LocalFileSystemModule());
        var host = new PluginHost(catalog);

        Assert.Equal(new PluginLoaded("tekium.viewer.pdf"), host.Load(Pdf).Value);
        Assert.Equal((0, 0, 255), await DrawLeftAsync(catalog, file));
        WeakReference context = Assert.IsType<PluginUnloading>((await host.UnloadAsync("tekium.viewer.pdf")).Value).Context;
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the PDF plugin's load context is still referenced after unloading");

        Assert.Equal(new PluginLoaded("tekium.viewer.pdf"), host.Load(Pdf).Value);
        Assert.Equal((0, 0, 255), await DrawLeftAsync(catalog, file));
        await host.UnloadAsync("tekium.viewer.pdf");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Opens the file with the registered viewer, draws its first page, and reads the colour on its left.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]   // no plugin object may outlive this frame
    private static async Task<(byte R, byte G, byte B)> DrawLeftAsync(ModuleCatalog catalog, string file)
    {
        IFileViewer viewer = Assert.Single(catalog.Viewers).Viewer;
        Assert.True(catalog.TryGetFileSystem(VfsPath.LocalScheme, out Abstractions.FileSystem.IFileSystemProvider? local));
        byte[] bytes = await File.ReadAllBytesAsync(file);
        var probe = new ViewerProbe("a.pdf", bytes.Length, bytes);
        Assert.IsType<Matched>(viewer.Match(probe).Value);
        OpenViewResult opened = await viewer.OpenAsync(new ViewerSource(local, VfsPath.Local(file), probe), CancellationToken.None);
        await using IPageDocument document = Assert.IsType<PageView>(opened.Value).Document;
        Assert.Equal(new PageSize(200, 100), Assert.Single(document.Pages));
        byte[] pixels = new byte[40 * 20 * 4];
        Assert.IsType<PageRendered>((await document.RenderAsync(0, 40, 20, pixels, CancellationToken.None)).Value);
        int at = ((10 * 40) + 5) * 4;   // row 10, column 5: the left half
        return (pixels[at + 2], pixels[at + 1], pixels[at]);
    }
}
