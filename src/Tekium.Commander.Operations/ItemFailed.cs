using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>An entry the operation could not handle. The rest of the batch goes on.</summary>
/// <param name="Path">The entry.</param>
/// <param name="Error">What went wrong.</param>
internal readonly record struct ItemFailed(VfsPath Path, ItemError Error);
