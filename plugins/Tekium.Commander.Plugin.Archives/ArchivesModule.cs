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
        registry.AddFileSystem(new ZipFileSystem(registry.FileSystems));
        registry.AddArchiveFormat(new ArchiveFormat(".zip", ZipFileSystem.SchemeName));
    }
}
