namespace Tekium.Commander.Abstractions.Files;

/// <summary>Another process holds the entry (Windows sharing violation, a busy file on other systems).</summary>
/// <param name="Path">The entry.</param>
/// <param name="HoldingPid">The process holding it, when the provider can tell cheaply; otherwise null.</param>
public readonly record struct Locked(VfsPath Path, int? HoldingPid);
