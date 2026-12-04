using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Abstractions.Packing;

/// <summary>Reading the file being added failed, as its handle said.</summary>
/// <param name="Result">What the read returned; never <see cref="BytesRead"/>.</param>
public readonly record struct ContentNotRead(ReadResult Result);
