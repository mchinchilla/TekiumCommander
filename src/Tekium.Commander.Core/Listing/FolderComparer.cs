using System.Buffers;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Compares the files two panels show, as Total Commander's Shift+F2 does (docs/adr/0063). Names pair up exactly,
/// ordinal, as the same name does for compare by content. A file on one side only is marked there; of a pair, the newer
/// one; with the same time and different sizes, both. Folders are never marked, and a file facing a folder of the same
/// name is on one side. Only what each view shows takes part, so the filter and the hidden switch hold.
/// </summary>
/// <remarks>
/// Each side's files are sorted by name into a pooled index array and the two are merged: nothing is allocated per
/// file, and 100 000 against 100 000 is a sort of each plus one pass.
/// </remarks>
internal static class FolderComparer
{
    /// <summary>
    /// Times this close are the same: FAT and zip keep the time in 2-second steps, SFTP in whole seconds, so a faithful
    /// copy must not look newer.
    /// </summary>
    public const long ToleranceTicks = 2 * TimeSpan.TicksPerSecond;

    public static FolderComparison Compare(DirectoryListing leftListing, SortedView left, DirectoryListing rightListing, SortedView right)
    {
        ArgumentNullException.ThrowIfNull(leftListing);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(rightListing);
        ArgumentNullException.ThrowIfNull(right);

        var result = new FolderComparison(new bool[left.Count], new bool[right.Count]);
        int[] leftFiles = ArrayPool<int>.Shared.Rent(Math.Max(1, left.Count));
        int[] rightFiles = ArrayPool<int>.Shared.Rent(Math.Max(1, right.Count));
        try
        {
            int leftCount = SortedFiles(leftListing, left, leftFiles);
            int rightCount = SortedFiles(rightListing, right, rightFiles);
            int i = 0;
            int j = 0;
            while (i < leftCount || j < rightCount)
            {
                int order = i == leftCount ? 1
                    : j == rightCount ? -1
                    : left.NameAt(leftFiles[i]).SequenceCompareTo(right.NameAt(rightFiles[j]));
                if (order < 0)
                {
                    result.LeftMarks[leftFiles[i++]] = true;
                    result.OnlyLeft++;
                }
                else if (order > 0)
                {
                    result.RightMarks[rightFiles[j++]] = true;
                    result.OnlyRight++;
                }
                else
                {
                    Pair(result, leftListing, left, leftFiles[i++], rightListing, right, rightFiles[j++]);
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(leftFiles);
            ArrayPool<int>.Shared.Return(rightFiles);
        }

        return result;
    }

    private static void Pair(
        FolderComparison result, DirectoryListing leftListing, SortedView left, int l, DirectoryListing rightListing, SortedView right, int r)
    {
        ref readonly FileEntry a = ref leftListing[left.ListingIndex(l)];
        ref readonly FileEntry b = ref rightListing[right.ListingIndex(r)];
        long difference = a.LastWriteUtcTicks - b.LastWriteUtcTicks;
        if (difference > ToleranceTicks)
        {
            result.LeftMarks[l] = true;
            result.NewerLeft++;
        }
        else if (difference < -ToleranceTicks)
        {
            result.RightMarks[r] = true;
            result.NewerRight++;
        }
        else if (a.Size != b.Size)
        {
            result.LeftMarks[l] = true;
            result.RightMarks[r] = true;
            result.SizeDiffers++;
        }
        else
        {
            result.Same++;
        }
    }

    /// <summary>The view positions of the files (not folders) of a view, ordinal by name, into <paramref name="files"/>.</summary>
    private static int SortedFiles(DirectoryListing listing, SortedView view, int[] files)
    {
        int count = 0;
        for (int i = 0; i < view.Count; i++)
        {
            if (!listing[view.ListingIndex(i)].IsDirectory)
            {
                files[count++] = i;
            }
        }

        files.AsSpan(0, count).Sort((x, y) => view.NameAt(x).SequenceCompareTo(view.NameAt(y)));
        return count;
    }
}
