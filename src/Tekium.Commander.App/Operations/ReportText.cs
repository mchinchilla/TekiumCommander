using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Operations;

namespace Tekium.Commander.App.Operations;

/// <summary>
/// Turns an operation report into lines for the user. Skips the user chose are not reported. Every error case is named
/// in a union switch, so a new one does not compile without a message; the enum reasons cannot be checked by the
/// compiler, so a test walks every value of them.
/// </summary>
internal sealed class ReportText(Strings strings)
{
    /// <param name="report">What the operation did.</param>
    /// <returns>Nothing when all went well.</returns>
    public List<string> Lines(OperationReport report)
    {
        List<string> lines = [];
        if (report.Failed.Count > 0)
        {
            lines.Add(strings.ReportFailed(report.Failed.Count));
            foreach (ItemFailed item in report.Failed)
            {
                lines.Add(strings.ReportLine(Shown(item.Path), Reason(item.Error)));
            }
        }

        List<ItemSkipped> skipped = report.Skipped.FindAll(s => s.Reason != SkipReason.ConflictSkipped);
        if (skipped.Count > 0)
        {
            lines.Add(strings.ReportSkipped(skipped.Count));
            foreach (ItemSkipped item in skipped)
            {
                lines.Add(strings.ReportLine(Shown(item.Path), Reason(item.Reason)));
            }
        }

        if (report.NotUndone.Count > 0)
        {
            lines.Add(strings.ReportNotUndone(report.NotUndone.Count));
            foreach (NotUndoable item in report.NotUndone)
            {
                lines.Add(strings.ReportLine(Shown(item.Path), Reason(item.Reason)));
            }
        }

        if (lines.Count > 0 && report.End == OperationEnd.Cancelled)
        {
            lines.Insert(0, strings.ReportCancelled);
        }
        else if (report.End == OperationEnd.Interrupted)
        {
            lines.Insert(0, strings.ReportInterrupted);
        }

        return lines;
    }

    /// <summary>Paths are data: shown as they are, never translated.</summary>
    private static string Shown(VfsPath path) => VfsPaths.Display(path);

    private string Reason(ItemError error) => error switch
    {
        NotFound => strings.ErrorNotFound,
        NotAFile => strings.ErrorNotAFile,
        NotEmpty => strings.ErrorNotEmpty,
        AlreadyExists => strings.ErrorAlreadyExists,
        Denied => strings.ErrorDenied,
        Locked => strings.ErrorLocked,
        NoSpace => strings.ErrorNoSpace,
        InvalidName => strings.ErrorInvalidName,
        NotWritable => strings.ErrorNotWritable,
        TrashUnavailable => strings.ErrorTrashUnavailable,
        Unreadable unreadable => unreadable.Reason switch
        {
            UnreadableReason.Damaged => strings.ErrorUnreadableDamaged,
            UnreadableReason.Encrypted => strings.ErrorUnreadableEncrypted,
            UnreadableReason.Unsupported => strings.ErrorUnreadableUnsupported,
            _ => throw new InvalidOperationException("Unknown unreadable reason."),
        },
        Unavailable unavailable => unavailable.Reason switch
        {
            UnavailableReason.Unreachable => strings.ErrorUnavailableUnreachable,
            UnavailableReason.AuthenticationFailed => strings.ErrorUnavailableAuthenticationFailed,
            UnavailableReason.HostKeyDeclined => strings.ErrorUnavailableHostKeyDeclined,
            UnavailableReason.HostKeyChanged => strings.ErrorUnavailableHostKeyChanged,
            UnavailableReason.ConnectionLost => strings.ErrorUnavailableConnectionLost,
            _ => throw new InvalidOperationException("Unknown unavailable reason."),
        },
        Failed failed => strings.ErrorFailed(failed.NativeErrorCode),
        ChangedWhilePacked => strings.ErrorChangedWhilePacked,
    };

    private string Reason(SkipReason reason) => reason switch
    {
        SkipReason.ConflictSkipped => strings.DialogConflictSkip,
        SkipReason.SameEntry => strings.SkipSameEntry,
        SkipReason.KindMismatch => strings.SkipKindMismatch,
        SkipReason.IntoItself => strings.SkipIntoItself,
        SkipReason.Link => strings.SkipLink,
        SkipReason.ChangedSince => strings.SkipChangedSince,
        SkipReason.NoLongerEmpty => strings.SkipNoLongerEmpty,
        SkipReason.PlaceTaken => strings.SkipPlaceTaken,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    private string Reason(NotUndoableReason reason) => reason switch
    {
        NotUndoableReason.Overwritten => strings.NotUndoneOverwritten,
        NotUndoableReason.DeletedPermanently => strings.NotUndoneDeletedPermanently,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };
}
