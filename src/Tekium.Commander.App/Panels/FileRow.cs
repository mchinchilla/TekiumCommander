using System.Globalization;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// One visible row. Created only when the virtualizing panel realizes it, and copies everything it shows at
/// creation, so it never reads the listing again (the listing may be disposed after the panel moves on).
/// </summary>
internal sealed class FileRow
{
    public FileRow(DirectoryListing listing, int index)
    {
        ref readonly FileEntry entry = ref listing[index];
        Index = index;
        Name = listing.GetName(index);
        IsDirectory = entry.IsDirectory;
        IsHidden = (entry.Attributes & FileEntryAttributes.Hidden) != 0;
        // Culture formatting only: units and labels need the catalog (M2) and the OS 1000/1024 convention.
        SizeText = IsDirectory ? string.Empty : entry.Size.ToString("N0", CultureInfo.CurrentCulture);
        ModifiedText = entry.LastWriteTimeUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    }

    public int Index { get; }

    public string Name { get; }

    public bool IsDirectory { get; }

    public bool IsHidden { get; }

    public double Opacity => IsHidden ? 0.55 : 1.0;

    public string SizeText { get; }

    public string ModifiedText { get; }
}
