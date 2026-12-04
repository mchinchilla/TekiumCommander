namespace Tekium.Commander.Plugin.Archives.Library;

/// <summary>What reading a 7z or RAR entry needs (docs/adr/0043 §5).</summary>
/// <param name="Ordinal">Its place among the library's entries, in archive order.</param>
/// <param name="Crc">Its CRC-32; 0 when the archive keeps none, and then the content is not checked.</param>
/// <param name="Encrypted">Whether its content needs a password: listed, never read.</param>
internal readonly record struct LibraryEntryData(int Ordinal, uint Crc, bool Encrypted);
