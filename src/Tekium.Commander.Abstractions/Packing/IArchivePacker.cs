using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Abstractions.Packing;

/// <summary>
/// Writes one archive format (docs/adr/0042). The app walks what is packed, reads it and writes the result through the
/// providers; the packer only turns entries into the format's bytes. Registered with
/// <see cref="Modules.IModuleRegistry.AddPacker"/>.
/// </summary>
public interface IArchivePacker
{
    /// <summary>The name an archive of this format ends in: a dot and a name, e.g. <c>.zip</c> or <c>.tar.gz</c>.</summary>
    string Suffix { get; }

    /// <summary>The format's name as people know it (ZIP, TAR.GZ): a proper name, never translated.</summary>
    string FormatName { get; }

    /// <summary>Starts an archive written to <paramref name="output"/>, which stays the caller's to commit and dispose.</summary>
    /// <param name="output">A new, empty file.</param>
    /// <returns>The writer; the caller disposes it.</returns>
    IArchiveWriter Create(IWriteHandle output);
}
