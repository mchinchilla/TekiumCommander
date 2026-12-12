using System.Buffers;
using System.Text;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Listing;

/// <summary>
/// Compares the files two panels show, as Total Commander's Shift+F2 does (docs/adr/0063). Names pair up exactly,
/// ordinal, once both are in Unicode form C: <c>año</c> written decomposed, as HFS+ kept it, is the same name as the
/// precomposed one a Linux server or a zip carries. A file on one side only is marked there; of a pair, the newer
/// one; with the same time and different sizes, both. Folders are never marked, and a file facing a folder of the same
/// name is on one side. Only what each view shows takes part, so the filter and the hidden switch hold.
/// </summary>
/// <remarks>
/// Each side's files are sorted by name into a pooled index array and the two are merged: nothing is allocated per
/// file but a name not in form C, and 100 000 against 100 000 is a sort of each plus one pass.
/// </remarks>
internal static class FolderComparer
{
    /// <summary>
    /// Times this close are the same: FAT and zip keep the time in 2-second steps, SFTP in whole seconds, so a faithful
    /// copy must not look newer.
    /// </summary>
    public const long ToleranceTicks = 2 * TimeSpan.TicksPerSecond;

    /// <param name="leftListing">The left panel's listing.</param>
    /// <param name="left">What the left panel shows of it.</param>
    /// <param name="rightListing">The right panel's listing.</param>
    /// <param name="right">What the right panel shows of it.</param>
    /// <param name="byContent">
    /// Leave each pair of the same size unmarked, in <see cref="FolderComparison.Unsure"/>, to be read: with identical
    /// content it is not marked whatever its times (§6).
    /// </param>
    public static FolderComparison Compare(
        DirectoryListing leftListing, SortedView left, DirectoryListing rightListing, SortedView right, bool byContent = false)
    {
        ArgumentNullException.ThrowIfNull(leftListing);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(rightListing);
        ArgumentNullException.ThrowIfNull(right);

        var result = new FolderComparison(new bool[left.Count], new bool[right.Count]);
        var a = new Side(leftListing, left);
        var b = new Side(rightListing, right);
        try
        {
            int i = 0;
            int j = 0;
            while (i < a.Count || j < b.Count)
            {
                int order = i == a.Count ? 1
                    : j == b.Count ? -1
                    : a.Name(a.Files[i]).SequenceCompareTo(b.Name(b.Files[j]));
                if (order < 0)
                {
                    result.LeftMarks[a.Files[i++]] = true;
                    result.OnlyLeft++;
                }
                else if (order > 0)
                {
                    result.RightMarks[b.Files[j++]] = true;
                    result.OnlyRight++;
                }
                else
                {
                    Pair(result, leftListing, left, a.Files[i++], rightListing, right, b.Files[j++], byContent);
                }
            }
        }
        finally
        {
            a.Return();
            b.Return();
        }

        return result;
    }

    /// <summary>
    /// Which of a pair that differs is marked: the newer one (<paramref name="newer"/> 1 left, -1 right), or both when
    /// the times are the same (0).
    /// </summary>
    public static (bool Left, bool Right) MarksOf(int newer) => (newer >= 0, newer <= 0);

    private static void Pair(
        FolderComparison result, DirectoryListing leftListing, SortedView left, int l, DirectoryListing rightListing, SortedView right, int r, bool byContent)
    {
        ref readonly FileEntry a = ref leftListing[left.ListingIndex(l)];
        ref readonly FileEntry b = ref rightListing[right.ListingIndex(r)];
        long difference = a.LastWriteUtcTicks - b.LastWriteUtcTicks;
        int newer = difference > ToleranceTicks ? 1 : difference < -ToleranceTicks ? -1 : 0;
        if (byContent && a.Size == b.Size)
        {
            result.Unsure.Add(new UnsurePair(l, r, newer));
            return;
        }

        if (newer == 0 && a.Size == b.Size)
        {
            result.Same++;
            return;
        }

        (bool markLeft, bool markRight) = MarksOf(newer);
        result.LeftMarks[l] = markLeft;
        result.RightMarks[r] = markRight;
        switch (newer)
        {
            case 1:
                result.NewerLeft++;
                break;
            case -1:
                result.NewerRight++;
                break;
            default:
                result.SizeDiffers++;
                break;
        }
    }

    /// <summary>
    /// One panel's files: their view positions, ordinal by name in form C, and the form C of each name not already in
    /// it (null for the rest, which is every ASCII name).
    /// </summary>
    private readonly struct Side
    {
        private readonly SortedView _view;
        private readonly string?[] _composed;

        public Side(DirectoryListing listing, SortedView view)
        {
            _view = view;
            Files = ArrayPool<int>.Shared.Rent(Math.Max(1, view.Count));
            _composed = ArrayPool<string?>.Shared.Rent(Math.Max(1, view.Count));
            int count = 0;
            for (int i = 0; i < view.Count; i++)
            {
                _composed[i] = null;
                if (listing[view.ListingIndex(i)].IsDirectory)
                {
                    continue;
                }

                ReadOnlySpan<char> name = view.NameAt(i);
                if (!Ascii.IsValid(name) && !name.IsNormalized(NormalizationForm.FormC))
                {
                    _composed[i] = name.ToString().Normalize(NormalizationForm.FormC);
                }

                Files[count++] = i;
            }

            Count = count;
            Side self = this;
            Files.AsSpan(0, count).Sort((x, y) => self.Name(x).SequenceCompareTo(self.Name(y)));
        }

        /// <summary>View positions of the files, sorted; only the first <see cref="Count"/> are meaningful.</summary>
        public int[] Files { get; }

        public int Count { get; }

        /// <summary>The name at a view position, in form C.</summary>
        public ReadOnlySpan<char> Name(int viewIndex) => _composed[viewIndex] is { } composed ? composed : _view.NameAt(viewIndex);

        public void Return()
        {
            ArrayPool<int>.Shared.Return(Files);
            ArrayPool<string?>.Shared.Return(_composed, clearArray: true);
        }
    }
}
