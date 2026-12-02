namespace Tekium.Commander.Abstractions.Files;

/// <summary>An entry the provider moved to its trash, with what it needs to put it back.</summary>
/// <param name="Original">Where the entry was.</param>
/// <param name="Token">Where the provider keeps it: a path inside the trash, opaque to the caller.</param>
public readonly record struct TrashedEntry(VfsPath Original, string Token);
