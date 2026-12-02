namespace Tekium.Commander.Abstractions.Listing;

/// <summary>The path does not exist.</summary>
/// <param name="Path">The path that was requested.</param>
public readonly record struct NotFound(VfsPath Path);
