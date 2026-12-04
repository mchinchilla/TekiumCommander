using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Archives.Gzip;
using Tekium.Commander.Plugin.Archives.Packing;
using Tekium.Commander.Plugin.Archives.Tar;
using Tekium.Commander.Plugin.Archives.Zip;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>
/// Opens archives as read-only folders: zip, tar and gzip-compressed tar (docs/adr/0017, 0019, 0042); and packs into
/// the same three formats (docs/adr/0042).
/// </summary>
public sealed class ArchivesModule : ITekiumModule, IAsyncDisposable
{
    private GzipTarFileSystem? _gzipTar;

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

        if (registry.AddFileSystem(new TarFileSystem(registry.FileSystems)).Value is Registered)
        {
            registry.AddArchiveFormat(new ArchiveFormat(".tar", TarFileSystem.SchemeName));
        }

        // Owned by the module from here: its idle inflaters are released by DisposeAsync whether or not the scheme was free.
        _gzipTar = new GzipTarFileSystem(registry.FileSystems);
        if (registry.AddFileSystem(_gzipTar).Value is Registered)
        {
            registry.AddArchiveFormat(new ArchiveFormat(".tar.gz", GzipTarFileSystem.SchemeName));
            registry.AddArchiveFormat(new ArchiveFormat(".tgz", GzipTarFileSystem.SchemeName));
        }

        registry.AddPacker(new ZipPacker());
        registry.AddPacker(new TarPacker(gzip: false));
        registry.AddPacker(new TarPacker(gzip: true));
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _gzipTar?.DisposeAsync() ?? ValueTask.CompletedTask;
}
