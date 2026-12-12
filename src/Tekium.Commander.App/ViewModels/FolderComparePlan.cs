using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Operations;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// What compare folders found (docs/adr/0063), by name: it outlives the listings it came from while pairs are read
/// by content (§6), and a view can be replaced meanwhile. Each panel's place is kept, so marks are never put on another
/// folder that happens to hold the same names.
/// </summary>
internal sealed class FolderComparePlan(VfsPath leftPlace, VfsPath rightPlace)
{
    public VfsPath LeftPlace { get; } = leftPlace;

    public VfsPath RightPlace { get; } = rightPlace;

    /// <summary>Names to mark in the left panel.</summary>
    public List<string> Left { get; } = [];

    /// <summary>Names to mark in the right panel.</summary>
    public List<string> Right { get; } = [];

    /// <summary>By content: the pairs to read, in the same order as <see cref="Unsure"/>.</summary>
    public List<ComparePair> Pairs { get; } = [];

    /// <summary>By content: each pair's two names and which is newer (<see cref="UnsurePair.Newer"/>).</summary>
    public List<(string Left, string Right, int Newer)> Unsure { get; } = [];

    /// <summary>By content: the size of one file of each pair, summed.</summary>
    public long Bytes { get; set; }

    /// <summary>Files found the same on both sides.</summary>
    public int Same { get; set; }

    public bool Differs => Left.Count + Right.Count > 0;

    /// <summary>Records what reading pair <paramref name="index"/> found: marked by the same rule as a date, or the same.</summary>
    public void Settle(int index, bool differs)
    {
        (string left, string right, int newer) = Unsure[index];
        if (!differs)
        {
            Same++;
            return;
        }

        (bool markLeft, bool markRight) = FolderComparer.MarksOf(newer);
        if (markLeft)
        {
            Left.Add(left);
        }

        if (markRight)
        {
            Right.Add(right);
        }
    }
}
