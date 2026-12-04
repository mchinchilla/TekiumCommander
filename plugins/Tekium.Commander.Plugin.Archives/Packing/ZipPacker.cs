using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>ZIP, through the standard library's writer (docs/adr/0042 §3): deflate, zip64 when needed, any stream.</summary>
internal sealed class ZipPacker : IArchivePacker
{
    public string Suffix => ".zip";

    public string FormatName => "ZIP";

    public IArchiveWriter Create(IWriteHandle output) => new ZipArchiveWriter(output);
}
