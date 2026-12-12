namespace Tekium.Commander.Operations.Comparing;

/// <summary>The files differ in size, as their providers report it: nothing was read (docs/adr/0062 §2).</summary>
/// <param name="LeftLength">Bytes in the first file.</param>
/// <param name="RightLength">Bytes in the second.</param>
internal readonly record struct DifferentSize(long LeftLength, long RightLength);
