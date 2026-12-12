using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Operations.Comparing;

namespace Tekium.Commander.Operations;

/// <summary>
/// Runs a comparison in the queue (docs/adr/0062), for its progress and its cancel button. The answer about the content
/// goes to <see cref="OperationReport.Comparison"/>; a file that cannot be read is a failure in the report, like any
/// operation's, and leaves no answer.
/// </summary>
internal sealed class CompareWalker(OperationContext context) : IComparisonProgress
{
    public async Task RunAsync(VfsPath left, VfsPath right)
    {
        if (!context.TryProvider(left, out IFileSystemProvider? leftProvider))
        {
            context.Fail(left, new Unreadable(left, UnreadableReason.Unsupported));
            context.Finish(OperationEnd.Completed);
            return;
        }

        if (!context.TryProvider(right, out IFileSystemProvider? rightProvider))
        {
            context.Fail(right, new Unreadable(right, UnreadableReason.Unsupported));
            context.Finish(OperationEnd.Completed);
            return;
        }

        context.Begin(left);
        ContentComparison result = await ContentComparer.CompareAsync(leftProvider, left, rightProvider, right, this, context.Token).ConfigureAwait(false);
        switch (result)
        {
            case SameContent or DifferentSize or DifferentContent:
                context.Report.Comparison = result;
                context.Done();
                context.Finish(OperationEnd.Completed);
                break;
            case ComparisonFailed failed:
                context.Fail(failed.Path, failed.Error);
                context.Finish(OperationEnd.Completed);
                break;
            case ComparisonCancelled:
                context.Finish(OperationEnd.Cancelled);
                break;
        }
    }

    public void Sized(long bytes) => context.Found(1, bytes);

    public void Compared(long bytes) => context.Advance(bytes);
}
