namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Something already exists at the path, and the operation does not replace it. Checked atomically by the provider
/// (create-new, rename without replace), so it is the authority on conflicts, not an earlier stat.
/// </summary>
/// <param name="Path">The path that is taken.</param>
public readonly record struct AlreadyExists(VfsPath Path);
