using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.App.Tests;

/// <summary>Registers one scripted provider, the way a plugin would.</summary>
internal sealed class SingleProviderModule(IFileSystemProvider provider) : ITekiumModule
{
    public string Id => "test";

    public void Register(IModuleRegistry registry) => registry.AddFileSystem(provider);
}
