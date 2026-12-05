using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Packing;

/// <summary>
/// What macOS leaves beside the user's files and an archive should not carry (docs/adr/0047). Matched by name and kind
/// only: no allocation, once per entry walked.
/// </summary>
/// <param name="DesktopServicesStore">Leave out .DS_Store, the Finder's per-folder view file.</param>
/// <param name="AppleDouble">
/// Leave out ._name files, the extended attributes and resource fork macOS writes beside a file on volumes that cannot
/// hold them, and the __MACOSX folder Archive Utility puts them in.
/// </param>
internal readonly record struct PackExclusions(bool DesktopServicesStore, bool AppleDouble)
{
    private const string StoreName = ".DS_Store";
    private const string AppleDoublePrefix = "._";
    private const string AppleDoubleFolder = "__MACOSX";

    /// <summary>Everything goes in.</summary>
    public static PackExclusions None => default;

    /// <summary>Both left out: the default.</summary>
    public static PackExclusions MacMetadata => new(DesktopServicesStore: true, AppleDouble: true);

    /// <summary>Whether anything is left out at all; when not, a walk need not look at names.</summary>
    public bool Any => DesktopServicesStore || AppleDouble;

    /// <summary>Whether an entry with this name and kind stays out of the archive.</summary>
    public bool Excludes(ReadOnlySpan<char> name, FileEntryKind kind)
    {
        // Case ignored: macOS volumes are case-insensitive by default, so either spelling is the same file.
        if (kind == FileEntryKind.Directory)
        {
            return AppleDouble && name.Equals(AppleDoubleFolder, StringComparison.OrdinalIgnoreCase);
        }

        return (DesktopServicesStore && name.Equals(StoreName, StringComparison.OrdinalIgnoreCase))
            || (AppleDouble && name.Length > AppleDoublePrefix.Length && name.StartsWith(AppleDoublePrefix, StringComparison.Ordinal));
    }
}
