namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>Where a tar entry's content lies: one contiguous range right after its header.</summary>
/// <param name="DataOffset">Offset of the content in the archive.</param>
/// <param name="Unsupported">Stored in a form this provider does not reconstruct (sparse): listed, never read.</param>
internal readonly record struct TarEntryData(long DataOffset, bool Unsupported);
