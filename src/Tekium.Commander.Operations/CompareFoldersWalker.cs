using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Operations.Comparing;

namespace Tekium.Commander.Operations;

/// <summary>
/// Runs compare folders by content in the queue (docs/adr/0063 §6), for its progress and its cancel button. One pair
/// at a time: two providers that serve one call at a time, a server or an archive, are never asked for two. A pair that
/// cannot be read is a failure of the report and its answer says so; the walk goes on to the next pair. Cancelled, the
/// answers are left incomplete and the operation ends cancelled.
/// </summary>
internal sealed class CompareFoldersWalker(OperationContext context) : IComparisonProgress
{
    public async Task RunAsync(IReadOnlyList<ComparePair> pairs, long bytes)
    {
        var answers = new ContentComparison[pairs.Count];
        context.BeginScan();
        context.Found(pairs.Count, bytes);
        context.EndScan();
        for (int i = 0; i < pairs.Count; i++)
        {
            ComparePair pair = pairs[i];
            if (!context.TryProvider(pair.Left, out IFileSystemProvider? leftProvider)
                || !context.TryProvider(pair.Right, out IFileSystemProvider? rightProvider))
            {
                var unsupported = new Unreadable(pair.Left, UnreadableReason.Unsupported);
                answers[i] = new ComparisonFailed(pair.Left, unsupported);
                context.Fail(pair.Left, unsupported);
                continue;
            }

            context.Begin(pair.Left);
            ContentComparison answer = await ContentComparer.CompareAsync(leftProvider, pair.Left, rightProvider, pair.Right, this, context.Token)
                .ConfigureAwait(false);
            answers[i] = answer;
            switch (answer)
            {
                case SameContent or DifferentSize or DifferentContent:
                    context.Done();
                    break;
                case ComparisonFailed failed:
                    context.Fail(failed.Path, failed.Error);
                    break;
                case ComparisonCancelled:
                    context.Finish(OperationEnd.Cancelled);
                    return;
            }
        }

        context.Report.Comparisons = answers;
        context.Finish(OperationEnd.Completed);
    }

    /// <summary>The total was counted from the listings before the first pair.</summary>
    public void Sized(long bytes)
    {
    }

    public void Compared(long bytes) => context.Advance(bytes);
}
