using SharpCompress.Common;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Plugin.Archives.Compressed;

namespace Tekium.Commander.Plugin.Archives.Blocking;

/// <summary>
/// What an exception out of the compression library means (docs/adr/0043 §3). The library says everything with
/// exceptions, of many types, some generic (a damaged bzip2 stream is an <see cref="InvalidOperationException"/>), and
/// has bugs that throw (a solid RAR read out of order: <see cref="NullReferenceException"/>). Every call into it is
/// caught whole and named here; what is not a failed read of ours, a cancellation, a password or a missing volume is a
/// damaged archive. Nothing past this boundary sees an exception (invariant 3).
/// </summary>
internal static class LibraryFailure
{
    public static ReadResult Of(Exception exception, VfsPath path, CancellationToken cancellationToken)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is SourceFailedException failed)
            {
                return failed.Result;   // our own read failed first: that is what happened
            }
        }

        return exception switch
        {
            OperationCanceledException when cancellationToken.IsCancellationRequested => new Cancelled(),
            CryptographicException => new Unreadable(path, UnreadableReason.Encrypted),
            IncompleteArchiveException or MultiVolumeExtractionException or MultipartStreamRequiredException or NotSupportedException
                => new Unreadable(path, UnreadableReason.Unsupported),
            _ => new Unreadable(path, UnreadableReason.Damaged),
        };
    }
}
