using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Operations.Tests;

internal sealed class MemoryModule(params IFileSystemProvider[] providers) : ITekiumModule
{
    public string Id => "memory";

    public void Register(IModuleRegistry registry)
    {
        foreach (IFileSystemProvider provider in providers)
        {
            registry.AddFileSystem(provider);
        }
    }
}
