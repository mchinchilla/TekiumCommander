using Tekium.Commander.Abstractions.FileSystem;

namespace Tekium.Commander.Operations;

/// <summary>
/// How many files a copy or move handles at once (docs/adr/0024 §1). Two declarations, kept apart: what a provider
/// tolerates and whether it gains. One at a time unless an end gains; then as many as every end tolerates, up to
/// <see cref="Cap"/>.
/// </summary>
internal static class TransferWidth
{
    /// <summary>An estimate, to be fixed by measuring (docs/adr/0024, step 4).</summary>
    public const int Cap = 8;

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
