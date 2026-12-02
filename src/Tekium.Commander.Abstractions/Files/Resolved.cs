namespace Tekium.Commander.Abstractions.Files;

/// <summary>The path with every link along it followed.</summary>
/// <param name="Path">Where the entry really is.</param>
public readonly record struct Resolved(VfsPath Path);
