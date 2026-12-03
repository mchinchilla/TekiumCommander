using Tekium.Commander.Abstractions.FileSystem;

namespace Tekium.Commander.Operations;

/// <summary>
/// How many files a copy or move handles at once (docs/adr/0024 §1). Two declarations, kept apart: what a provider
/// tolerates and whether it gains. One at a time unless an end gains; then as many as every end tolerates, up to
/// <see cref="Cap"/>.
/// </summary>
internal static class TransferWidth
{
    /// <summary>
    /// Measured (docs/adr/0024, step 4): 100 small uploads at +50 ms take 105.6 s one at a time, 14.5 s at 8, 8.1 s at
    /// 16 and 5.2 s at 32. Past 16 the gain shrinks while the server's open files keep doubling.
    /// </summary>
    public const int Cap = 16;

    public static int Of(IFileSystemProvider target, ReadOnlySpan<IFileSystemProvider> sources)
    {
        bool gains = target.GainsFromConcurrentTransfers;
        int tolerated = Math.Min(target.MaxConcurrentTransfers, Cap);
        foreach (IFileSystemProvider source in sources)
        {
            gains |= source.GainsFromConcurrentTransfers;
            tolerated = Math.Min(tolerated, source.MaxConcurrentTransfers);
        }

        return gains ? Math.Max(tolerated, 1) : 1;
    }
}
