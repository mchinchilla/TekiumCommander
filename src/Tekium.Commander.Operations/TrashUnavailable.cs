using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>The provider has no trash: deleting there is only permanent, and the user has to ask for that.</summary>
/// <param name="Path">The entry.</param>
internal readonly record struct TrashUnavailable(VfsPath Path);
