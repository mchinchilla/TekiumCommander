namespace Tekium.Commander.Abstractions.Files;

/// <summary>The target file was created with the source's content.</summary>
/// <param name="Bytes">Bytes copied.</param>
public readonly record struct Copied(long Bytes);
