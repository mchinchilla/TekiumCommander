using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations.Comparing;

/// <summary>One of the files could not be opened or read to its end; nothing is known about the content.</summary>
/// <param name="Path">The file that failed, as it was asked for: a link, not where it leads.</param>
/// <param name="Error">Why.</param>
internal sealed record ComparisonFailed(VfsPath Path, ItemError Error);
