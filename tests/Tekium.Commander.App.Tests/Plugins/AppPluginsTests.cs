using Tekium.Commander.App.Plugins;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Plugins;
using Xunit;

namespace Tekium.Commander.App.Tests.Plugins;

/// <summary>
/// Until the startup plugins are in, Enter hands no file to the system: an archive's format may not be registered yet
/// (docs/adr/0018, 0048). The window waits on <see cref="AppPlugins.Loaded"/>.
/// </summary>
public sealed class AppPluginsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tekium-app-plugins-").FullName;

    [Fact]
    public async Task LoadedCompletesOnlyOnceLoadingHasRun()
    {
        var plugins = new AppPlugins(new PluginHost(new ModuleCatalog()), _folder);
        Assert.False(plugins.Loaded.IsCompleted);

        await plugins.LoadAsync();

        Assert.True(plugins.Loaded.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task AFolderThatIsNotThereStillEndsTheWait()
    {
        var plugins = new AppPlugins(new PluginHost(new ModuleCatalog()), Path.Join(_folder, "missing"));

        await plugins.LoadAsync();

        Assert.True(plugins.Loaded.IsCompleted);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
