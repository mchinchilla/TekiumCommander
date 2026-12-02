using Tekium.Commander.FileSystem.Reading;

namespace Tekium.Commander.FileSystem;

/// <summary>Picks the fastest directory reader the current OS offers.</summary>
internal static class DirectoryReaders
{
    public static IDirectoryReader ForCurrentOs()
    {
        var portable = new EnumeratorDirectoryReader();
        return OperatingSystem.IsMacOS() ? new BulkAttributeDirectoryReader(portable) : portable;
    }

    /// <summary>
    /// Names-first reader, or null where a full read is already cheap: on Windows the metadata comes with the
    /// enumeration. On macOS and Linux a full read pays per inode; names alone do not (docs/adr/0012).
    /// </summary>
    public static IDirectoryReader? NamesForCurrentOs() => OperatingSystem.IsWindows() ? null : new EnumeratorDirectoryReader(namesOnly: true);
}
