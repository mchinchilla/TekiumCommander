using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Archives.Tar;
using Tekium.Commander.Plugin.Archives.Zip;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>Opens archives as read-only folders: zip and uncompressed tar (docs/adr/0017, 0019).</summary>
public sealed class ArchivesModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.archives";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        // A suffix is claimed only with our own provider: if another module has the scheme, its provider would get our files.
        if (registry.AddFileSystem(new ZipFileSystem(registry.FileSystems)).Value is Registered)
        {
            registry.AddArchiveFormat(new ArchiveFormat(".zip", ZipFileSystem.SchemeName));
        }

        // Only uncompressed tar: a .tar.gz has no random access, so every entry read would inflate from the start
        // (docs/adr/0019).
        if (registry.AddFileSystem(new TarFileSystem(registry.FileSystems)).Value is Registered)
        {
            registry.AddArchiveFormat(new ArchiveFormat(".tar", TarFileSystem.SchemeName));
        }
    }
}
