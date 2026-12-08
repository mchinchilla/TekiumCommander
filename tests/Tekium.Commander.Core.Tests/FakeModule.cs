using Tekium.Commander.Abstractions.Connections;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Core.Tests;

internal sealed class FakeModule(string id, params IFileSystemProvider[] providers) : ITekiumModule
{
    public string Id { get; } = id;

    public List<RegistrationResult> Results { get; } = [];

    /// <summary>Archive formats to register after the providers.</summary>
    public List<ArchiveFormat> Formats { get; init; } = [];

    /// <summary>Packers to register after the formats.</summary>
    public List<IArchivePacker> Packers { get; init; } = [];

    /// <summary>Remote schemes to register last.</summary>
    public List<RemoteScheme> Remotes { get; init; } = [];

    /// <summary>Session lists to register after the remote schemes.</summary>
    public List<IRemoteSessions> Sessions { get; init; } = [];

    /// <summary>The registry handed over, to check what the host offers.</summary>
    public IModuleRegistry? Registry { get; private set; }

    /// <summary>The lookup the registry handed over, as a plugin would keep it.</summary>
    public IFileSystemLookup? Lookup { get; private set; }

    public void Register(IModuleRegistry registry)
    {
        Registry = registry;
        Lookup = registry.FileSystems;
        foreach (IFileSystemProvider provider in providers)
        {
            Results.Add(registry.AddFileSystem(provider));
        }

        foreach (ArchiveFormat format in Formats)
        {
            Results.Add(registry.AddArchiveFormat(format));
        }

        foreach (IArchivePacker packer in Packers)
        {
            Results.Add(registry.AddPacker(packer));
        }

        foreach (RemoteScheme remote in Remotes)
        {
            Results.Add(registry.AddRemoteScheme(remote));
        }

        foreach (IRemoteSessions sessions in Sessions)
        {
            Results.Add(registry.AddRemoteSessions(sessions));
        }
    }
}
