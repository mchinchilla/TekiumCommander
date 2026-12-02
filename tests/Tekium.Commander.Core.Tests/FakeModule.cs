using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Core.Tests;

internal sealed class FakeModule(string id, params IFileSystemProvider[] providers) : ITekiumModule
{
    public string Id { get; } = id;

    public List<RegistrationResult> Results { get; } = [];

    public void Register(IModuleRegistry registry)
    {
        foreach (IFileSystemProvider provider in providers)
        {
            Results.Add(registry.AddFileSystem(provider));
        }
    }
}
