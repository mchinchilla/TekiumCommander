namespace Tekium.Commander.Plugin.Archives.Tar;

/// <summary>What one 512-byte block turned out to be.</summary>
internal enum TarHeaderStatus
{
    /// <summary>A header with a valid checksum.</summary>
    Valid,

    /// <summary>A zero block: the end of the archive.</summary>
    End,

    /// <summary>Not a header: bad checksum or a size that cannot be read.</summary>
    Damaged,
}
