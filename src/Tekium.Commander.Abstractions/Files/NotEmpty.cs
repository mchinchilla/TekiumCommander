namespace Tekium.Commander.Abstractions.Files;

/// <summary>The directory still has entries. Deleting is one entry at a time; the caller empties it first.</summary>
/// <param name="Path">The directory.</param>
public readonly record struct NotEmpty(VfsPath Path);
