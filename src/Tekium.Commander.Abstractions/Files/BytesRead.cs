namespace Tekium.Commander.Abstractions.Files;

/// <summary>A read completed. Zero means end of file.</summary>
/// <param name="Count">Bytes placed at the start of the buffer.</param>
public readonly record struct BytesRead(int Count);
