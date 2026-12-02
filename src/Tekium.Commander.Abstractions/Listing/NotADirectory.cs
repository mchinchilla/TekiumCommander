namespace Tekium.Commander.Abstractions.Listing;

/// <summary>The path exists but is not a directory.</summary>
/// <param name="Path">The path that was requested.</param>
public readonly record struct NotADirectory(VfsPath Path);
