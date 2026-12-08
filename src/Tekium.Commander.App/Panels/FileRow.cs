using System.ComponentModel;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Operations;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// One visible row. Created only when the virtualizing panel realizes it, and copies everything it shows at
/// creation, so it never reads the listing again (the listing may be disposed after the panel moves on).
/// Only the mark changes afterwards, and a folder's size once Space has measured it (docs/adr/0057).
/// </summary>
internal sealed class FileRow : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs IsMarkedChanged = new(nameof(IsMarked));
    private static readonly PropertyChangedEventArgs SizeTextChanged = new(nameof(SizeText));

    private bool _isMarked;

    /// <summary>Name of the synthetic row that goes up one level. A path token, never translated (invariant 11).</summary>
    public const string ParentName = "..";

    private FileRow(int rowIndex, string name, string stem, string extension, bool isParent, bool isDirectory, bool isHidden, string sizeText, string modifiedText)
    {
        RowIndex = rowIndex;
        Name = name;
        Stem = stem;
        Extension = extension;
        IsParent = isParent;
        IsDirectory = isDirectory;
        IsHidden = isHidden;
        SizeText = sizeText;
        ModifiedText = modifiedText;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Marked for the next operation (docs/adr/0014). Never true for "..".</summary>
    public bool IsMarked
    {
        get => _isMarked;
        set
        {
            if (_isMarked == value || IsParent)
            {
                return;
            }

            _isMarked = value;
            PropertyChanged?.Invoke(this, IsMarkedChanged);
        }
    }

    /// <summary>Position in the panel, ".." included.</summary>
    public int RowIndex { get; }

    /// <summary>Full name, as on disk.</summary>
    public string Name { get; }

    /// <summary>Name without the extension column part; the full name for folders.</summary>
    public string Stem { get; }

    public string Extension { get; }

    public bool IsParent { get; }

    public bool IsDirectory { get; }

    public bool ShowFolderGlyph => IsDirectory && !IsParent;

    public bool IsHidden { get; }

    public double Opacity => IsHidden ? 0.55 : 1.0;

    /// <summary>Blank for a folder until Space measures it.</summary>
    public string SizeText { get; private set; }

    /// <summary>A folder's size, measured after the row was created.</summary>
    public void ShowSize(string text)
    {
        if (SizeText != text)
        {
            SizeText = text;
            PropertyChanged?.Invoke(this, SizeTextChanged);
        }
    }

    public string ModifiedText { get; }

    public static FileRow Parent(int rowIndex) =>
        new(rowIndex, ParentName, ParentName, string.Empty, true, true, false, string.Empty, string.Empty);

    public static FileRow FromListing(
        int rowIndex, DirectoryListing listing, int listingIndex, RowFormat format, IReadOnlySet<string>? marked = null, IReadOnlyDictionary<string, FolderSize>? folderSizes = null)
    {
        ref readonly FileEntry entry = ref listing[listingIndex];
        string name = listing.GetName(listingIndex);
        bool directory = entry.IsDirectory;
        int dot = directory ? -1 : FileNameExtension.Start(name);   // "archive.tar.gz" shows "tar.gz" apart
        bool split = dot > 0;
        // Names-first listing: size and time are unknown, not zero or 1970. Blank until the full listing replaces it.
        bool pending = (entry.Attributes & FileEntryAttributes.MetadataPending) != 0;
        var row = new FileRow(
            rowIndex,
            name,
            split ? name[..dot] : name,
            split ? name[(dot + 1)..] : string.Empty,
            false,
            directory,
            (entry.Attributes & FileEntryAttributes.Hidden) != 0,
            directory ? (folderSizes is not null && folderSizes.TryGetValue(name, out FolderSize measured) ? format.FolderSize(measured) : string.Empty)
            : pending ? string.Empty : format.Size(entry.Size),
            pending ? string.Empty : format.Date(entry.LastWriteTimeUtc));
        row._isMarked = marked?.Contains(name) == true;
        return row;
    }
}
