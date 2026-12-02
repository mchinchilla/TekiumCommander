using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Plugins.Tests;

/// <summary>
/// The SFTP plugin is the first with dependencies of its own: they must load from its folder, into its context, and
/// leave with it (docs/adr/0023).
/// </summary>
public sealed class SftpPluginTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "plugins", "sftp");

    [Fact]
    public void ItShipsItsDependenciesButNotTheContract()
    {
        Assert.True(File.Exists(Path.Combine(Folder, "Renci.SshNet.dll")));
        Assert.True(File.Exists(Path.Combine(Folder, "BouncyCastle.Cryptography.dll")));
        Assert.False(File.Exists(Path.Combine(Folder, "Tekium.Commander.Abstractions.dll")));
    }

    [Fact]
    public async Task ItRegistersSftpAsRemoteLoadsSshNetFromItsOwnFolderAndIsCollected()
    {
        var catalog = new ModuleCatalog();
        var host = new PluginHost(catalog);

        WeakReference context = await LoadInspectAndUnloadAsync(host, catalog);
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the SFTP plugin's load context is still referenced after unloading");
        Assert.False(catalog.TryGetDefaultPort("sftp", out _));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> LoadInspectAndUnloadAsync(PluginHost host, ModuleCatalog catalog)
    {
        Assert.Equal(new PluginLoaded("tekium.sftp"), host.Load(Folder).Value);
        Assert.True(catalog.TryGetDefaultPort("sftp", out int port));
        Assert.Equal(22, port);
        Inspect();
        return Assert.IsType<PluginUnloading>((await host.UnloadAsync("tekium.sftp")).Value).Context;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Inspect()
    {
        AssemblyLoadContext context = Assert.Single(AssemblyLoadContext.All, c => c.Name == "Tekium.Commander.Plugin.Sftp");

        // Registering touched no SSH.NET type: the library loads on the first connection, not at startup.
        Assert.DoesNotContain(context.Assemblies, a => a.GetName().Name == "Renci.SshNet");

        Assembly ssh = context.LoadFromAssemblyName(new AssemblyName("Renci.SshNet"));
        Assert.Same(context, AssemblyLoadContext.GetLoadContext(ssh));
        Assert.Equal(Path.GetFullPath(Folder), Path.GetDirectoryName(ssh.Location));
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "Renci.SshNet");
    }
}
