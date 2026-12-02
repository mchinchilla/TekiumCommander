using Tekium.Commander.Abstractions.FileSystem;

namespace Tekium.Commander.Abstractions.Modules;

/// <summary>What a module can contribute. Grows with the milestones (commands, viewers, catalogs).</summary>
public interface IModuleRegistry
{
    /// <summary>Registers a file system provider for its <see cref="IFileSystemProvider.Scheme"/>.</summary>
    /// <param name="provider">The provider.</param>
    /// <returns>Whether the scheme was free.</returns>
    RegistrationResult AddFileSystem(IFileSystemProvider provider);
}
