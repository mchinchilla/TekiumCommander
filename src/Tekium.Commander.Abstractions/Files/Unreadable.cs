namespace Tekium.Commander.Abstractions.Files;

/// <summary>
/// The content cannot be read as its format says it should: a damaged or truncated archive, an encrypted entry, a
/// compression method this build does not know (docs/adr/0016). Not an I/O error; retrying does not help.
/// </summary>
/// <param name="Path">What could not be read.</param>
/// <param name="Reason">Why.</param>
public readonly record struct Unreadable(VfsPath Path, UnreadableReason Reason);
