namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// The file system is out of reach: the server does not answer, refuses the account or its key, or the connection
/// dropped (docs/adr/0022). Not about the entry: every other entry on that file system fails the same way, so an
/// operation stops at the first one instead of failing each.
/// </summary>
/// <param name="Path">What was being reached.</param>
/// <param name="Reason">Why.</param>
public readonly record struct Unavailable(VfsPath Path, UnavailableReason Reason);
