using System.Runtime.CompilerServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Plugins.Tests;

/// <summary>Loading, refusing and unloading plugins from their folders (docs/adr/0015).</summary>
public sealed class PluginHostTests : IDisposable
{
    private static readonly string Probe = Path.Combine(AppContext.BaseDirectory, "plugins", "probe");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "tekium-plugins-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void TheProbeIsBuiltWithoutItsOwnCopyOfTheContract()
    {
        Assert.True(File.Exists(Path.Combine(Probe, PluginHost.ManifestName)));
        Assert.False(File.Exists(Path.Combine(Probe, "Tekium.Commander.Abstractions.dll")));
    }

    [Fact]
    public void ALoadedPluginServesItsSchemeThroughTheCatalog()
    {
        var catalog = new ModuleCatalog();
        var host = new PluginHost(catalog);

        Assert.Equal(new PluginLoaded("tekium.probe"), host.Load(Probe).Value);

        Assert.True(catalog.TryGetFileSystem("probe", out IFileSystemProvider? provider));
        Assert.Equal(1, ListCount(provider));
        Assert.Equal(["tekium.probe"], host.LoadedIds);
    }

    [Fact]
    public void AnUnloadedPluginIsCollected()
    {
        var catalog = new ModuleCatalog();
        var host = new PluginHost(catalog);

        WeakReference context = LoadUseAndUnload(host, catalog);
        for (int i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive, "the plugin's load context is still referenced after unloading");
        Assert.False(catalog.TryGetFileSystem("probe", out _));
        Assert.Empty(host.LoadedIds);
    }

    [Fact]
    public async Task AnUnloadedPluginCanBeLoadedAgain()
    {
        var catalog = new ModuleCatalog();
        var host = new PluginHost(catalog);
        host.Load(Probe);
        Assert.IsType<PluginUnloading>((await host.UnloadAsync("tekium.probe")).Value);

        Assert.IsType<PluginLoaded>(host.Load(Probe).Value);
        Assert.True(catalog.TryGetFileSystem("probe", out _));
    }

    [Fact]
    public void LoadingTheSameIdTwiceIsRefused()
    {
        var host = new PluginHost(new ModuleCatalog());
        host.Load(Probe);

        Assert.Equal(new PluginInvalid(Probe, PluginProblem.DuplicateId), host.Load(Probe).Value);
    }

    [Fact]
    public async Task UnloadingWhatIsNotLoadedIsReported() =>
        Assert.Equal(new PluginNotLoaded("nothing"), (await new PluginHost(new ModuleCatalog()).UnloadAsync("nothing")).Value);

    [Fact]
    public void TheContractAssemblyCarriesTheContractVersion()
    {
        Version? version = typeof(ContractVersion).Assembly.GetName().Version;
        Assert.Equal((ContractVersion.Major, ContractVersion.Minor), (version?.Major, version?.Minor));
    }

    [Theory]
    [InlineData(0, 99)]
    [InlineData(1, 0)]
    public void APluginBuiltForAnotherContractIsRefusedBeforeItsCodeLoads(int hostMajor, int hostMinor)
    {
        string folder = CopyProbe(manifest => manifest);
        var catalog = new ModuleCatalog();

        PluginLoadResult result = new PluginHost(catalog, new Version(hostMajor, hostMinor)).Load(folder);

        Assert.Equal(new PluginIncompatible("tekium.probe", ContractVersion.Major, ContractVersion.Minor), result.Value);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "Tekium.Commander.Plugin.Probe" && a.Location.StartsWith(folder, StringComparison.Ordinal));
        Assert.False(catalog.TryGetFileSystem("probe", out _));
    }

    [Theory]
    [InlineData("not json", nameof(PluginProblem.MalformedManifest))]
    [InlineData("{ \"id\": \"x\" }", nameof(PluginProblem.MalformedManifest))]
    [InlineData("{ \"id\": \"x\", \"assembly\": \"Missing.dll\", \"module\": \"M\" }", nameof(PluginProblem.MissingAssembly))]
    [InlineData("{ \"id\": \"x\", \"assembly\": \"../../evil.dll\", \"module\": \"M\" }", nameof(PluginProblem.MissingAssembly))]
    [InlineData("{ \"id\": \"x\", \"assembly\": \"tekium-plugin.json\", \"module\": \"M\" }", nameof(PluginProblem.NotAPlugin))]
    public void ABadManifestIsReportedWithoutRunningAnything(string manifest, string problem)
    {
        string folder = CopyProbe(_ => manifest);

        Assert.Equal(new PluginInvalid(folder, Enum.Parse<PluginProblem>(problem)), new PluginHost(new ModuleCatalog()).Load(folder).Value);
    }

    [Fact]
    public void AFolderWithoutAManifestIsNotAPlugin()
    {
        Directory.CreateDirectory(_scratch);

        Assert.Equal(new PluginInvalid(_scratch, PluginProblem.MissingManifest), new PluginHost(new ModuleCatalog()).Load(_scratch).Value);
    }

    [Fact]
    public void AModuleTypeThatDoesNotExistFailsAndLeavesNothingBehind()
    {
        string folder = CopyProbe(manifest => manifest.Replace("ProbeModule", "NoSuchModule", StringComparison.Ordinal));
        var catalog = new ModuleCatalog();
        var host = new PluginHost(catalog);

        Assert.IsType<PluginFailed>(host.Load(folder).Value);
        Assert.Empty(host.LoadedIds);
        Assert.Empty(catalog.ModuleIds);
    }

    [Fact]
    public void APluginInALaterDirectoryWithAnIdAlreadyLoadedIsRefused()
    {
        // The app loads the bundled plugins first, then the user's (docs/adr/0025 §2): the bundled one keeps its id.
        string bundled = CopyProbeInto(Path.Combine(_scratch, "bundled"));
        string user = CopyProbeInto(Path.Combine(_scratch, "user"));
        var host = new PluginHost(new ModuleCatalog());

        List<PluginLoadResult> results = host.LoadAll(bundled, user);

        Assert.Equal(2, results.Count);
        Assert.Equal(new PluginLoaded("tekium.probe"), results[0].Value);
        Assert.Equal(new PluginInvalid(Path.Combine(user, "plugin"), PluginProblem.DuplicateId), results[1].Value);
    }

    [Fact]
    public void AMissingDirectoryAmongSeveralIsSkipped()
    {
        string user = Path.GetDirectoryName(CopyProbe(manifest => manifest))!;

        List<PluginLoadResult> results = new PluginHost(new ModuleCatalog()).LoadAll(Path.Combine(_scratch, "absent"), user);

        Assert.Equal(new PluginLoaded("tekium.probe"), Assert.Single(results).Value);
    }

    [Fact]
    public void AMissingPluginsDirectoryLoadsNothing() =>
        Assert.Empty(new PluginHost(new ModuleCatalog()).LoadAll(Path.Combine(_scratch, "absent")));

    [Theory]
    [InlineData("hang", "did not shut down")]
    [InlineData("throw", "InvalidOperationException")]
    public async Task AShutdownThatHangsOrThrowsIsReportedAndTheUnloadGoesOn(string behavior, string problem)
    {
        string folder = CopyProbe(manifest => manifest);
        await File.WriteAllTextAsync(Path.Combine(folder, "probe-shutdown"), behavior, TestContext.Current.CancellationToken);
        var catalog = new ModuleCatalog();
        var host = new PluginHost(catalog) { ShutdownTimeout = TimeSpan.FromMilliseconds(200) };
        Assert.IsType<PluginLoaded>(host.Load(folder).Value);

        PluginUnloading unloading = Assert.IsType<PluginUnloading>((await host.UnloadAsync("tekium.probe")).Value);

        Assert.Contains(problem, unloading.ShutdownProblem, StringComparison.Ordinal);
        Assert.False(catalog.TryGetFileSystem("probe", out _));
        Assert.Empty(host.LoadedIds);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_scratch))
        {
            return;
        }

        // Windows refuses to delete a DLL that is still mapped: let unloaded plugins be collected first. One whose
        // shutdown hangs stays loaded for the life of the test process, so its copy is left in the temp folder.
        for (int i = 0; i < 10; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        try
        {
            Directory.Delete(_scratch, recursive: true);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
        }
    }

    /// <summary>Use through the catalog, as the app does, then unload. Out of line: no local may root the plugin.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadUseAndUnload(PluginHost host, ModuleCatalog catalog)
    {
        host.Load(Probe);
        catalog.TryGetFileSystem("probe", out IFileSystemProvider? provider);
        Assert.Equal(1, ListCount(provider!));
        // Waited synchronously: an async helper's state would outlive the call and could root the plugin.
        PluginUnloading unloading = Assert.IsType<PluginUnloading>(host.UnloadAsync("tekium.probe").GetAwaiter().GetResult().Value);
        Assert.Null(unloading.ShutdownProblem);
        return unloading.Context;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ListCount(IFileSystemProvider provider)
    {
        // Synchronous on purpose: an async helper's state would outlive the call and could root the plugin.
        Task<ListResult> pending = provider.ListAsync(new VfsPath("probe", "/"), CancellationToken.None).AsTask();
        Assert.True(pending.IsCompletedSuccessfully);
        using DirectoryListing listing = Assert.IsType<Listed>(pending.Result.Value).Listing;
        return listing.Count;
    }

    /// <summary>A plugins directory holding one unchanged copy of the probe, in a folder named "plugin".</summary>
    private static string CopyProbeInto(string directory)
    {
        string folder = Path.Combine(directory, "plugin");
        Directory.CreateDirectory(folder);
        foreach (string file in Directory.GetFiles(Probe))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        return directory;
    }

    private string CopyProbe(Func<string, string> manifest)
    {
        string folder = Path.Combine(_scratch, "plugin");
        Directory.CreateDirectory(folder);
        foreach (string file in Directory.GetFiles(Probe))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        string path = Path.Combine(folder, PluginHost.ManifestName);
        File.WriteAllText(path, manifest(File.ReadAllText(path)));
        return folder;
    }
}
