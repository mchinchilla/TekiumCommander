using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Viewing;

/// <summary>Nothing serves the file's scheme any more (its plugin was unloaded).</summary>
/// <param name="Path">The file.</param>
internal readonly record struct NoProvider(VfsPath Path);
