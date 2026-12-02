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
}
