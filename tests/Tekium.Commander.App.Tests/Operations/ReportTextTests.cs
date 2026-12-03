using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Operations;
using Tekium.Commander.Operations;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>
/// The enum reasons are switched with a throwing default, which the compiler cannot check: this walks every value, so
/// a new reason without a message fails here instead of in front of the user.
/// </summary>
public sealed class ReportTextTests
{
    private readonly ReportText _text = new(Formats.Invariant().Strings);

    [Fact]
    public void EverySkipReasonTheUserDidNotChooseHasItsOwnMessage()
    {
        var report = new OperationReport();
        foreach (SkipReason reason in Enum.GetValues<SkipReason>())
        {
            report.Skipped.Add(new ItemSkipped(VfsPath.Local("/" + reason), reason));
        }

        List<string> lines = _text.Lines(report);

        int reported = Enum.GetValues<SkipReason>().Length - 1;   // ConflictSkipped: the user's own answer
        Assert.Equal($"{reported} items were left alone:", lines[0]);
        Assert.Equal(reported, lines.Skip(1).Select(l => l[(l.IndexOf(": ", StringComparison.Ordinal) + 2)..]).Distinct().Count());
        Assert.DoesNotContain(lines, l => l.StartsWith("/" + SkipReason.ConflictSkipped, StringComparison.Ordinal));
    }

    [Fact]
    public void EveryNotUndoableReasonHasItsOwnMessage()
    {
        var report = new OperationReport();
        foreach (NotUndoableReason reason in Enum.GetValues<NotUndoableReason>())
        {
            report.NotUndone.Add(new NotUndoable(VfsPath.Local("/" + reason), reason));
        }

        List<string> lines = _text.Lines(report);

        int count = Enum.GetValues<NotUndoableReason>().Length;
        Assert.Equal(count + 1, lines.Count);
        Assert.Equal(count, lines.Skip(1).Distinct().Count());
    }

    [Fact]
    public void EveryUnavailableReasonHasItsOwnMessage()
    {
        var report = new OperationReport();
        foreach (UnavailableReason reason in Enum.GetValues<UnavailableReason>())
        {
            VfsPath path = VfsPath.Local("/" + reason);
            report.Failed.Add(new ItemFailed(path, new Unavailable(path, reason)));
        }

        List<string> lines = _text.Lines(report);

        int count = Enum.GetValues<UnavailableReason>().Length;
        Assert.Equal(count + 1, lines.Count);
        Assert.Equal(count, lines.Skip(1).Select(l => l[(l.IndexOf(": ", StringComparison.Ordinal) + 2)..]).Distinct().Count());
    }

    [Fact]
    public void AnInterruptedOperationSaysWhyItStopped()
    {
        VfsPath path = VfsPath.Local("/a");
        var report = new OperationReport { End = OperationEnd.Interrupted };
        report.Failed.Add(new ItemFailed(path, new Unavailable(path, UnavailableReason.ConnectionLost)));

        Assert.Equal(
            ["The operation stopped: a location could no longer be reached.", "1 item failed:", "/a: The connection to the server was lost."],
            _text.Lines(report));
    }

    [Fact]
    public void ACancelledOperationSaysSoAboveItsProblems()
    {
        var report = new OperationReport { End = OperationEnd.Cancelled };
        report.Failed.Add(new ItemFailed(VfsPath.Local("/a"), new Denied(VfsPath.Local("/a"))));

        Assert.Equal(["The operation was cancelled.", "1 item failed:", "/a: Permission denied."], _text.Lines(report));
    }

    [Fact]
    public void EachWayContentCannotBeReadHasItsOwnMessage()
    {
        var report = new OperationReport();
        foreach (UnreadableReason reason in Enum.GetValues<UnreadableReason>())
        {
            VfsPath path = VfsPath.Local("/" + reason);
            report.Failed.Add(new ItemFailed(path, new Unreadable(path, reason)));
        }

        List<string> lines = _text.Lines(report);

        int count = Enum.GetValues<UnreadableReason>().Length;
        Assert.Equal(count + 1, lines.Count);
        Assert.Equal(count, lines.Skip(1).Select(l => l[(l.IndexOf(": ", StringComparison.Ordinal) + 2)..]).Distinct().Count());
    }

    [Fact]
    public void AnEntryInsideAnArchiveIsReportedWithTheArchivesPath()
    {
        var report = new OperationReport();
        VfsPath inner = new("zip", "/docs/x.txt") { Container = new VfsContainer(VfsPath.Local(Listings.Under("a.zip"))) };
        report.Failed.Add(new ItemFailed(inner, new Unreadable(inner, UnreadableReason.Damaged)));

        // With the disk's separator throughout, as the location box shows it.
        Assert.Equal(Listings.Under("a.zip", "docs", "x.txt") + ": The archive is damaged.", _text.Lines(report)[1]);
    }

    [Fact]
    public void NothingWrongMeansNoReport() => Assert.Empty(_text.Lines(new OperationReport { Done = 3 }));
}
