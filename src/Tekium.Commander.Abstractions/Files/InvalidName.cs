namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// The target cannot hold this name: a character it forbids, a reserved name, or too long. Common when copying
/// between systems (a ':' onto FAT or Windows).
/// </summary>
/// <param name="Path">The path that was refused.</param>
public readonly record struct InvalidName(VfsPath Path);
