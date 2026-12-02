namespace Tekium.Commander.Abstractions.Files;

/// <summary>The path is a directory or another non-regular entry, and the operation needs a file.</summary>
/// <param name="Path">The path that was requested.</param>
public readonly record struct NotAFile(VfsPath Path);
