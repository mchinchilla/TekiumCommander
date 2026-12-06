using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.App.Tests;

/// <summary>A remote file system, the way the SFTP plugin registers one: a provider and its scheme's default port.</summary>
internal sealed class RemoteModule(IFileSystemProvider provider, int defaultPort) : ITekiumModule
{
    public string Id => "test.remote";

    public void Register(IModuleRegistry registry)
    {
        registry.AddFileSystem(provider);
        registry.AddRemoteScheme(new RemoteScheme(provider.Scheme, defaultPort));
    }
}
