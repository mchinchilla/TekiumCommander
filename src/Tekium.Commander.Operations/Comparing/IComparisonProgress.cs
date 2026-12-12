namespace Tekium.Commander.Operations.Comparing;

/// <summary>Hears how far a comparison is (docs/adr/0062). Called on whatever thread the reads finish on.</summary>
internal interface IComparisonProgress
{
    /// <summary>Both files are the same size and reading starts.</summary>
    /// <param name="bytes">Bytes in each file.</param>
    void Sized(long bytes);

    /// <summary>A chunk of each file was compared.</summary>
    /// <param name="bytes">Bytes of each file compared since the last call.</param>
    void Compared(long bytes);
}
