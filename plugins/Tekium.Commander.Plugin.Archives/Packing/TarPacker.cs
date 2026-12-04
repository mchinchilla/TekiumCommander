using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Plugin.Archives.Packing;

/// <summary>
/// TAR, plain or compressed, through this plugin's own writer (docs/adr/0042 §3, 0043 §6).
/// </summary>
/// <param name="suffix">The file name suffix it writes.</param>
/// <param name="formatName">How the format is named.</param>
/// <param name="compress">Wraps the archive in the compressor; null for a plain tar.</param>
internal sealed class TarPacker(string suffix, string formatName, Func<Stream, Stream>? compress) : IArchivePacker
{
    public string Suffix => suffix;

    public string FormatName => formatName;

    public IArchiveWriter Create(IWriteHandle output) => new TarArchiveWriter(output, compress);
}
