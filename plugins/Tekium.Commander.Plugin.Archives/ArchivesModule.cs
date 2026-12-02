using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Archives.Zip;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>Opens archives as read-only folders (docs/adr/0017).</summary>
public sealed class ArchivesModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.archives";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        // Only claim .zip with our own provider: if another module has the scheme, its provider would get our files.
        if (registry.AddFileSystem(new ZipFileSystem(registry.FileSystems)).Value is Registered)
        {
            registry.AddArchiveFormat(new ArchiveFormat(".zip", ZipFileSystem.SchemeName));
        }
    }
}
