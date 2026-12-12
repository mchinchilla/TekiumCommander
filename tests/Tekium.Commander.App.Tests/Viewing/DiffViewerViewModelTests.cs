using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Viewing;
using Tekium.Commander.Core.Diffing;
using Xunit;

namespace Tekium.Commander.App.Tests.Viewing;

/// <summary>The diff viewer's comparison (docs/adr/0064): long files, long lines, and reads that fail.</summary>
public sealed class DiffViewerViewModelTests
{
    private readonly RowFormat _format = Formats.Invariant();

    [Fact]
    public Task AFileLongerThanOneBatchIsComparedToTheEnd() => UiThread.Run(async () =>
    {
        int count = (DiffViewerViewModel.ReadBatch * 2) + 1000;
        string[] left = Lines(count);
        string[] right = Lines(count);
        right[count - 3] = "changed near the end";

        await using DiffViewerViewModel diff = Open(left, right);
        await WindowHarness.Until(() => !diff.IsComparing);

        DiffRows rows = diff.Rows!;
        Assert.Equal(count, rows.Count);
        Assert.Equal(1, rows.Changes);
        Assert.Equal(new DiffRow(count - 3, count - 3, DiffRowKind.Changed), rows[count - 3]);
    });

    [Fact]
    public Task AFileOfExactlyOneBatchIsNotReadAsLonger() => UiThread.Run(async () =>
    {
        string[] left = Lines(DiffViewerViewModel.ReadBatch);
        string[] right = [.. Lines(DiffViewerViewModel.ReadBatch), "one more"];

        await using DiffViewerViewModel diff = Open(left, right);
        await WindowHarness.Until(() => !diff.IsComparing);

        Assert.Equal(1, diff.Rows!.Changes);
        Assert.Equal(new DiffRow(-1, DiffViewerViewModel.ReadBatch, DiffRowKind.Inserted), diff.Rows[DiffViewerViewModel.ReadBatch]);
    });

    [Fact]
    public Task LinesThatDifferOnlyPastTheCutAreNeverTheSame() => UiThread.Run(async () =>
    {
        string common = new('x', DiffViewerViewModel.CompareChars + 10);
        string[] left = ["first", common + "a", "last"];
        string[] right = ["first", common + "b", "last"];

        await using DiffViewerViewModel diff = Open(left, right);
        await WindowHarness.Until(() => !diff.IsComparing);

        Assert.Equal(1, diff.Rows!.Changes);
        Assert.Equal(new DiffRow(1, 1, DiffRowKind.Changed), diff.Rows[1]);
        Assert.NotEqual(_format.Strings.DiffStatusOnlyBreaks, diff.StatusText);
    });

    [Fact]
    public Task AReadThatFailsWhileComparingIsSaid() => UiThread.Run(async () =>
    {
        var right = new ScriptedTextDocument(["a"]) { Broken = true };
        await using var diff = new DiffViewerViewModel(new ScriptedTextDocument(["a"]), right, "l", "/l", "r", "/r", ["text"], _format, static _ => { });

        diff.Start();
        await WindowHarness.Until(() => !diff.IsComparing);

        Assert.Null(diff.Rows);
        Assert.Equal(_format.Strings.ErrorFailed(5), diff.Problem);
    });

    [Fact]
    public Task AReadThatFailsAfterComparingIsSaid() => UiThread.Run(async () =>
    {
        // Lines show as they are read again: a dropped connection must not leave empty rows and nothing said.
        var left = new ScriptedTextDocument(Lines(10));
        await using var diff = new DiffViewerViewModel(left, new ScriptedTextDocument(Lines(10)), "l", "/l", "r", "/r", ["text"], _format, static _ => { });
        diff.Start();
        await WindowHarness.Until(() => !diff.IsComparing);
        Assert.Null(diff.Problem);

        left.Broken = true;
        Assert.Null(diff.Left.LineAt(0));
        await WindowHarness.Until(() => diff.Problem is not null);

        Assert.Equal(_format.Strings.ErrorFailed(5), diff.Problem);
    });

    [Fact]
    public Task ClosingDisposesBothDocuments() => UiThread.Run(async () =>
    {
        var left = new ScriptedTextDocument(Lines(10));
        var right = new ScriptedTextDocument(Lines(10));
        var diff = new DiffViewerViewModel(left, right, "l", "/l", "r", "/r", ["text"], _format, static _ => { });
        diff.Start();

        await diff.CloseAsync();

        Assert.True(left.Disposed);
        Assert.True(right.Disposed);
        Assert.True(diff.Closed.IsCompleted);
    });

    private DiffViewerViewModel Open(string[] left, string[] right)
    {
        // The viewer owns both documents and disposes them when the caller disposes it.
#pragma warning disable CA2000
        var diff = new DiffViewerViewModel(new ScriptedTextDocument(left), new ScriptedTextDocument(right), "l", "/l", "r", "/r", ["text"], _format, static _ => { });
#pragma warning restore CA2000
        diff.Start();
        return diff;
    }

    private static string[] Lines(int count)
    {
        string[] lines = new string[count];
        for (int i = 0; i < count; i++)
        {
            lines[i] = "line " + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return lines;
    }
}
