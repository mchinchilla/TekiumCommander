namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Source and target are on different volumes, so a rename cannot move the entry. Expected: the caller copies, then
/// deletes the source.
/// </summary>
public readonly record struct CrossDevice;
