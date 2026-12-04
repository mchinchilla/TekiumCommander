using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Viewing;

/// <summary>No loaded viewer shows this file: a binary file, or a format whose viewer is not installed.</summary>
/// <param name="Path">The file.</param>
internal readonly record struct NoViewer(VfsPath Path);
