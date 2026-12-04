using System.IO.Compression;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.Xz;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Plugin.Archives.Compressed;
using Tekium.Commander.Plugin.Archives.Library;
using Tekium.Commander.Plugin.Archives.Packing;
using Tekium.Commander.Plugin.Archives.Tar;
using Tekium.Commander.Plugin.Archives.Zip;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>
/// Opens archives as read-only folders: zip, tar, tar compressed with gzip, bzip2 or xz, 7z and RAR (docs/adr/0017,
/// 0019, 0042, 0043); and packs into zip, tar, tar.gz and tar.bz2 (docs/adr/0042, 0043).
/// </summary>
public sealed class ArchivesModule : ITekiumModule, IAsyncDisposable
{
    /// <summary>Providers that hold decoders, threads or open archives between calls: released on dispose.</summary>
    private readonly List<IAsyncDisposable> _held = [];

    /// <inheritdoc />
    public string Id => "tekium.archives";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        IFileSystemLookup fileSystems = registry.FileSystems;

#pragma warning disable CA2000 // Each provider that holds anything is owned by _held from Add on, and disposed with the module.
        Add(registry, new ZipFileSystem(fileSystems), ".zip");
        Add(registry, new TarFileSystem(fileSystems), ".tar");
        Add(registry, new CompressedTarFileSystem(fileSystems, CompressedTarFileSystem.GzipScheme, () => new GzipDecoder()), ".tar.gz", ".tgz");
        Add(registry, new CompressedTarFileSystem(fileSystems, CompressedTarFileSystem.Bzip2Scheme, NewBzip2Decoder), ".tar.bz2", ".tbz2", ".tbz");
        Add(registry, new CompressedTarFileSystem(fileSystems, CompressedTarFileSystem.XzScheme, NewXzDecoder), ".tar.xz", ".txz");
        Add(registry, new SevenZipFileSystem(fileSystems), ".7z");
        Add(registry, new RarFileSystem(fileSystems), ".rar");
#pragma warning restore CA2000

        registry.AddPacker(new ZipPacker());
        registry.AddPacker(new TarPacker(".tar", "TAR", null));
        registry.AddPacker(new TarPacker(".tar.gz", "TAR.GZ", output => new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true)));
        registry.AddPacker(new TarPacker(".tar.bz2", "TAR.BZ2", output => new Bzip2Output(output)));
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (IAsyncDisposable held in _held)
        {
            await held.DisposeAsync().ConfigureAwait(false);
        }

        _held.Clear();
    }

    /// <summary>A bzip2 decoder; concatenated streams, as parallel compressors write them, are read through.</summary>
    internal static IDecoder NewBzip2Decoder() =>
        new BlockingDecoder(source => new BZip2Stream(source, SharpCompress.Compressors.CompressionMode.Decompress, decompressConcatenated: true));

    internal static IDecoder NewXzDecoder() => new BlockingDecoder(source => new XZStream(source));

    private void Add(IModuleRegistry registry, IFileSystemProvider provider, params string[] suffixes)
    {
        // Owned by the module from here, whether or not the scheme was free.
        if (provider is IAsyncDisposable held)
        {
            _held.Add(held);
        }

        // A suffix is claimed only with our own provider: if another module has the scheme, its provider would get our files.
        if (registry.AddFileSystem(provider).Value is not Registered)
        {
            return;
        }

        foreach (string suffix in suffixes)
        {
            registry.AddArchiveFormat(new ArchiveFormat(suffix, provider.Scheme));
        }
    }
}
