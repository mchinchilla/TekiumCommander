namespace Tekium.Commander.Abstractions.Listing;

/// <summary>The OS refused access.</summary>
/// <param name="Path">The path that was requested.</param>
public readonly record struct Denied(VfsPath Path);
