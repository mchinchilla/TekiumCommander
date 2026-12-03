using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Benchmarks;

/// <summary>Registers one SFTP provider built by the benchmark, so the engine finds it as F5 would.</summary>
internal sealed class SftpBenchModule(IFileSystemProvider provider) : ITekiumModule
{
    public string Id => "bench.sftp";

    public void Register(IModuleRegistry registry)
    {
        registry.AddFileSystem(provider);
        registry.AddRemoteScheme(new RemoteScheme("sftp", 22));
    }
}
