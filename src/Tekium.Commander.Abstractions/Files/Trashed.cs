namespace Tekium.Commander.Abstractions.Files;

/// <summary>The entry is in the trash.</summary>
/// <param name="Entry">What <see cref="FileSystem.ITrashFileSystemProvider.RestoreAsync"/> needs to put it back.</param>
public readonly record struct Trashed(TrashedEntry Entry);
