namespace Tekium.Commander.Core.Listing;

/// <summary>
/// What Shift+F2 found (docs/adr/0063): which rows to mark in each panel, by view position, and how many files fell
/// in each case. Files only; folders are never counted.
/// </summary>
internal sealed class FolderComparison
{
    public FolderComparison(bool[] leftMarks, bool[] rightMarks)
    {
        LeftMarks = leftMarks;
        RightMarks = rightMarks;
    }

    /// <summary>One flag per row of the left view: true marks it.</summary>
    public bool[] LeftMarks { get; }

    /// <summary>One flag per row of the right view: true marks it.</summary>
    public bool[] RightMarks { get; }

    /// <summary>Files only on the left.</summary>
    public int OnlyLeft { get; set; }

    /// <summary>Files only on the right.</summary>
    public int OnlyRight { get; set; }

    /// <summary>Files on both sides, the left one newer.</summary>
    public int NewerLeft { get; set; }

    /// <summary>Files on both sides, the right one newer.</summary>
    public int NewerRight { get; set; }

    /// <summary>Files on both sides with the same time and different sizes: both are marked.</summary>
    public int SizeDiffers { get; set; }

    /// <summary>Files on both sides with the same time and size.</summary>
    public int Same { get; set; }

    /// <summary>By content: the pairs of the same size, left unmarked until they are read.</summary>
    public List<UnsurePair> Unsure { get; } = [];

    /// <summary>True when any file was marked.</summary>
    public bool Differs => OnlyLeft + OnlyRight + NewerLeft + NewerRight + SizeDiffers > 0;
}
