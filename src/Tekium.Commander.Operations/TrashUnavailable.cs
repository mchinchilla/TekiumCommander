using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>
/// No trash for this entry, because the provider has none or its volume has none: deleting it is only permanent, and the
/// user has to ask for that.
/// </summary>
/// <param name="Path">The entry.</param>
internal readonly record struct TrashUnavailable(VfsPath Path);
