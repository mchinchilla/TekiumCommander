using System.Buffers;

namespace Tekium.Commander.Core.Diffing;

/// <summary>
/// The shortest edit script between two sequences of lines (docs/adr/0064), each line given as a number: equal
/// numbers are equal lines. Myers' O(ND) algorithm in linear space, splitting at the middle snake, after the common
/// head and tail are cut off. Two files that differ in a few places cost a pass over each; two that differ everywhere
/// cost as much as the budget allows, and the rest is given as one replacement.
/// </summary>
internal static class LineDiff
{
    /// <summary>
    /// Steps of the search before the rest is given up: about a second of work, so two large files that have nothing in
    /// common open, approximately, instead of hanging.
    /// </summary>
    public const long DefaultBudget = 400_000_000;

    public static LineDiffResult Compute(ReadOnlySpan<int> left, ReadOnlySpan<int> right, long budget = DefaultBudget)
    {
        var state = new State(budget);
        Diff(left, 0, right, 0, ref state);
        return new LineDiffResult(state.Hunks, state.Approximate);
    }

    private static void Diff(ReadOnlySpan<int> a, int aStart, ReadOnlySpan<int> b, int bStart, ref State state)
    {
        int head = a.CommonPrefixLength(b);
        a = a[head..];
        b = b[head..];
        aStart += head;
        bStart += head;
        int tail = CommonSuffixLength(a, b);
        a = a[..^tail];
        b = b[..^tail];
        if (a.IsEmpty || b.IsEmpty)
        {
            state.Add(aStart, a.Length, bStart, b.Length);
            return;
        }

        int x = 0;
        int y = 0;
        bool split = !state.Approximate && Bisect(a, b, ref state, out x, out y);
        if (!split)
        {
            // No middle snake: nothing in common, so all of it replaced is the shortest script. Out of budget: the same
            // replacement, but only an approximation, and said so.
            state.Add(aStart, a.Length, bStart, b.Length);
            return;
        }

        Diff(a[..x], aStart, b[..y], bStart, ref state);
        Diff(a[x..], aStart + x, b[y..], bStart + y, ref state);
    }

    /// <summary>
    /// Finds where a shortest path crosses the middle, searching from both ends at once; false when the two have no line
    /// in common, or when the budget ran out first, which sets <see cref="State.Approximate"/>. The two halves on each side of (<paramref name="x"/>, <paramref name="y"/>) are then diffed on their own.
    /// </summary>
    private static bool Bisect(ReadOnlySpan<int> a, ReadOnlySpan<int> b, ref State state, out int x, out int y)
    {
        int n = a.Length;
        int m = b.Length;
        int maxD = (n + m + 1) / 2;
        int offset = maxD;
        int length = (2 * maxD) + 2;
        int[] forward = ArrayPool<int>.Shared.Rent(length);
        int[] backward = ArrayPool<int>.Shared.Rent(length);
        try
        {
            Span<int> v1 = forward.AsSpan(0, length);
            Span<int> v2 = backward.AsSpan(0, length);
            v1.Fill(-1);
            v2.Fill(-1);
            v1[offset + 1] = 0;
            v2[offset + 1] = 0;
            int delta = n - m;
            bool front = (delta & 1) != 0;   // an odd delta meets on a forward step, an even one on a backward step
            int k1Start = 0;
            int k1End = 0;
            int k2Start = 0;
            int k2End = 0;
            for (int d = 0; d < maxD; d++)
            {
                state.Spent += (2L * d) + 2;
                if (state.Spent > state.Budget)
                {
                    state.Approximate = true;
                    break;
                }

                for (int k1 = -d + k1Start; k1 <= d - k1End; k1 += 2)
                {
                    int k1Offset = offset + k1;
                    int x1 = k1 == -d || (k1 != d && v1[k1Offset - 1] < v1[k1Offset + 1]) ? v1[k1Offset + 1] : v1[k1Offset - 1] + 1;
                    int y1 = x1 - k1;
                    if (x1 < n && y1 < m)
                    {
                        int snake = a[x1..].CommonPrefixLength(b[y1..]);
                        x1 += snake;
                        y1 += snake;
                        state.Spent += snake;
                    }

                    v1[k1Offset] = x1;
                    if (x1 > n)
                    {
                        k1End += 2;   // ran off the right edge
                    }
                    else if (y1 > m)
                    {
                        k1Start += 2;   // ran off the bottom edge
                    }
                    else if (front)
                    {
                        int k2Offset = offset + delta - k1;
                        if (k2Offset >= 0 && k2Offset < length && v2[k2Offset] != -1 && x1 >= n - v2[k2Offset])
                        {
                            x = x1;
                            y = y1;
                            return true;
                        }
                    }
                }

                for (int k2 = -d + k2Start; k2 <= d - k2End; k2 += 2)
                {
                    int k2Offset = offset + k2;
                    int x2 = k2 == -d || (k2 != d && v2[k2Offset - 1] < v2[k2Offset + 1]) ? v2[k2Offset + 1] : v2[k2Offset - 1] + 1;
                    int y2 = x2 - k2;
                    if (x2 < n && y2 < m)
                    {
                        int snake = CommonSuffixLength(a[..(n - x2)], b[..(m - y2)]);
                        x2 += snake;
                        y2 += snake;
                        state.Spent += snake;
                    }

                    v2[k2Offset] = x2;
                    if (x2 > n)
                    {
                        k2End += 2;
                    }
                    else if (y2 > m)
                    {
                        k2Start += 2;
                    }
                    else if (!front)
                    {
                        int k1Offset = offset + delta - k2;
                        if (k1Offset >= 0 && k1Offset < length && v1[k1Offset] != -1)
                        {
                            int x1 = v1[k1Offset];
                            int y1 = offset + x1 - k1Offset;
                            if (x1 >= n - x2)
                            {
                                x = x1;
                                y = y1;
                                return true;
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(forward);
            ArrayPool<int>.Shared.Return(backward);
        }

        x = 0;
        y = 0;
        return false;
    }

    private static int CommonSuffixLength(ReadOnlySpan<int> a, ReadOnlySpan<int> b)
    {
        int count = Math.Min(a.Length, b.Length);
        int i = 0;
        while (i < count && a[a.Length - 1 - i] == b[b.Length - 1 - i])
        {
            i++;
        }

        return i;
    }

    private struct State(long budget)
    {
        public readonly long Budget = budget;
        public long Spent;
        public bool Approximate;
        public readonly List<DiffHunk> Hunks = [];

        /// <summary>Adds a run of differing lines, joined to the one before when they touch.</summary>
        public readonly void Add(int leftStart, int leftCount, int rightStart, int rightCount)
        {
            if (leftCount == 0 && rightCount == 0)
            {
                return;
            }

            if (Hunks.Count > 0 && Hunks[^1] is var last
                && last.LeftStart + last.LeftCount == leftStart && last.RightStart + last.RightCount == rightStart)
            {
                Hunks[^1] = last with { LeftCount = last.LeftCount + leftCount, RightCount = last.RightCount + rightCount };
                return;
            }

            Hunks.Add(new DiffHunk(leftStart, leftCount, rightStart, rightCount));
        }
    }
}
