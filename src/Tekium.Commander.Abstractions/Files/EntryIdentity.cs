namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// Which file an entry is, independent of the path that reached it: device and inode on Unix, volume serial and file
/// index on Windows. Two paths with equal identities are the same file (a link, a hard link, a name that differs only
/// in case on a case-insensitive volume), so overwriting one with the other would destroy it.
/// </summary>
/// <param name="Volume">Device or volume serial.</param>
/// <param name="File">Inode or file index within the volume.</param>
public readonly record struct EntryIdentity(ulong Volume, ulong File);
