namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// The volume holding the entry has no trash (a network share, a volume where one cannot be created). Nothing was
/// touched: deleting it is only possible permanently, and the user has to ask for that.
/// </summary>
/// <param name="Path">The entry.</param>
public readonly record struct NoTrash(VfsPath Path);
