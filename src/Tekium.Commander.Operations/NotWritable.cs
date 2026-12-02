using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>The target's provider cannot write (an archive opened for browsing).</summary>
/// <param name="Path">The target.</param>
internal readonly record struct NotWritable(VfsPath Path);
