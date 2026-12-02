namespace Tekium.Commander.Abstractions.Files;

/// <summary>The target volume or quota is full.</summary>
/// <param name="Path">The entry being written.</param>
public readonly record struct NoSpace(VfsPath Path);
