namespace Tekium.Commander.Operations.Comparing;

/// <summary>
/// The files differ: <paramref name="Offset"/> is the first byte that is not the same in both. When one file ends
/// before the other (it changed after its size was read), it is where the shorter one ends.
/// </summary>
/// <param name="Offset">From the start of the files, counted from zero.</param>
internal readonly record struct DifferentContent(long Offset);
