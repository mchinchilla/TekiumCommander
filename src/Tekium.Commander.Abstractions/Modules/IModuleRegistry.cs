using Tekium.Commander.Abstractions.FileSystem;

namespace Tekium.Commander.Abstractions.Modules;

/// <summary>What a module can contribute. Grows with the milestones (commands, viewers, catalogs).</summary>
public interface IModuleRegistry
{
    /// <summary>Every loaded provider, including those of modules loaded later. Safe to keep for the module's life.</summary>
    IFileSystemLookup FileSystems { get; }

    /// <summary>Registers a file system provider for its <see cref="IFileSystemProvider.Scheme"/>.</summary>
    /// <param name="provider">The provider.</param>
    /// <returns>Whether the scheme was free.</returns>
    RegistrationResult AddFileSystem(IFileSystemProvider provider);

    /// <summary>Opens files ending in <see cref="ArchiveFormat.Suffix"/> as folders of a provider (docs/adr/0016).</summary>
    /// <param name="format">The suffix and the scheme that reads it.</param>
    /// <returns>Whether the suffix was free.</returns>
    /// <exception cref="ArgumentException">The suffix is not a dot followed by a name.</exception>
    RegistrationResult AddArchiveFormat(ArchiveFormat format);
}
