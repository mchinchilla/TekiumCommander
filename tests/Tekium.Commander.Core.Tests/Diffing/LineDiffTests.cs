using Tekium.Commander.Core.Diffing;
using Xunit;

namespace Tekium.Commander.Core.Tests.Diffing;

public sealed class LineDiffTests
{
    [Fact]
    public void EqualLinesHaveNoHunks()
    {
        LineDiffResult result = LineDiff.Compute([1, 2, 3], [1, 2, 3]);

        Assert.Empty(result.Hunks);
        Assert.False(result.Approximate);
    }

    [Fact]
    public void BothEmptyHaveNoHunks() => Assert.Empty(LineDiff.Compute([], []).Hunks);

    [Fact]
    public void EmptyAgainstLinesIsOneInsertion() =>
        Assert.Equal([new DiffHunk(0, 0, 0, 3)], LineDiff.Compute([], [1, 2, 3]).Hunks);

    [Fact]
    public void LinesAgainstEmptyIsOneDeletion() =>
        Assert.Equal([new DiffHunk(0, 2, 0, 0)], LineDiff.Compute([1, 2], []).Hunks);

    [Fact]
    public void AllDifferentIsOneReplacement() =>
        Assert.Equal([new DiffHunk(0, 3, 0, 2)], LineDiff.Compute([1, 2, 3], [4, 5]).Hunks);

    [Fact]
    public void AnInsertionAtTheStart() =>
        Assert.Equal([new DiffHunk(0, 0, 0, 1)], LineDiff.Compute([1, 2], [9, 1, 2]).Hunks);

    [Fact]
    public void AnInsertionAtTheEnd() =>
        Assert.Equal([new DiffHunk(2, 0, 2, 2)], LineDiff.Compute([1, 2], [1, 2, 8, 9]).Hunks);

    [Fact]
    public void ADeletionAtTheStartAndOneAtTheEnd() =>
        Assert.Equal([new DiffHunk(0, 1, 0, 0), new DiffHunk(3, 1, 2, 0)], LineDiff.Compute([7, 1, 2, 8], [1, 2]).Hunks);

    [Fact]
    public void AChangedLineInTheMiddle() =>
        Assert.Equal([new DiffHunk(2, 1, 2, 1)], LineDiff.Compute([1, 2, 3, 4, 5], [1, 2, 9, 4, 5]).Hunks);

    [Fact]
    public void SeveralHunksInOrder()
    {
        // a b c d e f g  →  a x c d f g h
        LineDiffResult result = LineDiff.Compute([1, 2, 3, 4, 5, 6, 7], [1, 24, 3, 4, 6, 7, 8]);

        Assert.Equal([new DiffHunk(1, 1, 1, 1), new DiffHunk(4, 1, 4, 0), new DiffHunk(7, 0, 6, 1)], result.Hunks);
    }

    [Fact]
    public void TheScriptIsShortest()
    {
        // The classic example of Myers' paper: ABCABBA → CBABAC takes 5 edits.
        int[] a = [1, 2, 3, 1, 2, 2, 1];
        int[] b = [3, 2, 1, 2, 1, 3];

        LineDiffResult result = LineDiff.Compute(a, b);

        Assert.Equal(5, Edits(result));
        AssertApplies(a, b, result);
    }

    [Fact]
    public void RandomEditsAreRebuiltExactly()
    {
        var random = new Xorshift(42);
        for (int round = 0; round < 200; round++)
        {
            int[] a = Lines(random, random.Next(0, 60));
            List<int> edited = [.. a];
            int edits = random.Next(0, 12);
            for (int e = 0; e < edits; e++)
            {
                int at = edited.Count == 0 ? 0 : random.Next(0, edited.Count);
                switch (random.Next(0, 3))
                {
                    case 0:
                        edited.Insert(at, random.Next(0, 8));
                        break;
                    case 1 when edited.Count > 0:
                        edited.RemoveAt(at);
                        break;
                    default:
                        if (edited.Count > 0)
                        {
                            edited[at] = random.Next(0, 8);
                        }

                        break;
                }
            }

            int[] b = [.. edited];
            LineDiffResult result = LineDiff.Compute(a, b);

            AssertApplies(a, b, result);
            Assert.True(Edits(result) <= 2 * edits, $"round {round}: {Edits(result)} edits for {edits} changes");
        }
    }

    [Fact]
    public void PastTheBudgetTheRestIsOneReplacementAndSaysSo()
    {
        int[] a = new int[2000];
        int[] b = new int[2000];
        for (int i = 0; i < a.Length; i++)
        {
            a[i] = i % 2 == 0 ? i : -1;      // every other line differs, so the edit script is long
            b[i] = i % 2 == 0 ? i : -2;
        }

        LineDiffResult cheap = LineDiff.Compute(a, b, budget: 1000);
        LineDiffResult full = LineDiff.Compute(a, b);

        Assert.True(cheap.Approximate);
        Assert.False(full.Approximate);
        AssertApplies(a, b, cheap);
        AssertApplies(a, b, full);
        Assert.Equal(2000, Edits(full));
    }

    [Fact]
    public void AHundredThousandLinesWithAFewChangesAreQuick()
    {
        int[] a = new int[100_000];
        for (int i = 0; i < a.Length; i++)
        {
            a[i] = i;
        }

        int[] b = [.. a];
        b[10] = -1;
        b[50_000] = -2;
        b[99_999] = -3;

        LineDiffResult result = LineDiff.Compute(a, b);

        Assert.Equal([new DiffHunk(10, 1, 10, 1), new DiffHunk(50_000, 1, 50_000, 1), new DiffHunk(99_999, 1, 99_999, 1)], result.Hunks);
        Assert.False(result.Approximate);
    }

    /// <summary>Lines deleted plus lines inserted.</summary>
    private static int Edits(LineDiffResult result)
    {
        int edits = 0;
        foreach (DiffHunk hunk in result.Hunks)
        {
            edits += hunk.LeftCount + hunk.RightCount;
        }

        return edits;
    }

    /// <summary>The hunks are in order, apart, and turn <paramref name="a"/> into <paramref name="b"/>; what is between them is equal.</summary>
    private static void AssertApplies(int[] a, int[] b, LineDiffResult result)
    {
        var rebuilt = new List<int>();
        int ai = 0;
        int bi = 0;
        foreach (DiffHunk hunk in result.Hunks)
        {
            Assert.True(hunk.LeftStart >= ai && hunk.RightStart >= bi, "hunks out of order");
            Assert.Equal(hunk.LeftStart - ai, hunk.RightStart - bi);
            for (; ai < hunk.LeftStart; ai++, bi++)
            {
                Assert.Equal(a[ai], b[bi]);
                rebuilt.Add(a[ai]);
            }

            Assert.True(hunk.LeftCount + hunk.RightCount > 0, "empty hunk");
            rebuilt.AddRange(b.AsSpan(hunk.RightStart, hunk.RightCount));
            ai += hunk.LeftCount;
            bi += hunk.RightCount;
        }

        Assert.Equal(a.Length - ai, b.Length - bi);
        rebuilt.AddRange(a.AsSpan(ai));
        Assert.Equal(b, rebuilt);
    }

    private static int[] Lines(Xorshift random, int count)
    {
        int[] lines = new int[count];
        for (int i = 0; i < count; i++)
        {
            lines[i] = random.Next(0, 8);
        }

        return lines;
    }

    /// <summary>Deterministic, and not System.Random (CA5394).</summary>
    private sealed class Xorshift(uint seed)
    {
        private uint _state = seed;

        public int Next(int min, int max)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return min + (int)(_state % (uint)(max - min));
        }
    }
}
