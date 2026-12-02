namespace Tekium.Commander.Abstractions.Files;

/// <summary>The file is open for reading. The receiver owns the handle and disposes it.</summary>
/// <param name="Handle">Sequential reader over the file's content.</param>
public readonly record struct Opened(IReadHandle Handle);
