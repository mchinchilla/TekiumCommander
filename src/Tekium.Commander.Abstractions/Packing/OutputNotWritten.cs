using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Abstractions.Packing;

/// <summary>Writing the archive failed, as its handle said.</summary>
/// <param name="Result">What the write returned; never <see cref="Written"/>.</param>
public readonly record struct OutputNotWritten(WriteResult Result);
