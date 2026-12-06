using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// A remote file system, the way the SFTP plugin registers one: a provider, its scheme's default port, and the servers
/// it offers for the connections window.
/// </summary>
internal sealed class RemoteModule(IFileSystemProvider provider, int defaultPort, params IConnectionSource[] sources) : ITekiumModule
{
    public string Id => "test.remote";

    public void Register(IModuleRegistry registry)
    {
        registry.AddFileSystem(provider);
        registry.AddRemoteScheme(new RemoteScheme(provider.Scheme, defaultPort));
        foreach (IConnectionSource source in sources)
        {
            registry.AddConnectionSource(source);
        }
    }
}
