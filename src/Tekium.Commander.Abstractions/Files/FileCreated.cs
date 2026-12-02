namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// A new, empty file exists and is open for writing. The receiver owns the handle: it writes, commits, and disposes it.
/// </summary>
/// <param name="Handle">Sequential writer.</param>
public readonly record struct FileCreated(IWriteHandle Handle);
