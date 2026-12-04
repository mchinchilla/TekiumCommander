using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>TAR, plain or compressed with gzip, through this plugin's own writer (docs/adr/0042 §3).</summary>
/// <param name="gzip">Whether the tar is compressed with gzip.</param>
internal sealed class TarPacker(bool gzip) : IArchivePacker
{
    public string Suffix => gzip ? ".tar.gz" : ".tar";

    public string FormatName => gzip ? "TAR.GZ" : "TAR";

    public IArchiveWriter Create(IWriteHandle output) => new TarArchiveWriter(output, gzip);
}
