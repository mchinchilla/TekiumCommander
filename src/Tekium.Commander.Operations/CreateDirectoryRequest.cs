using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Create one folder.</summary>
/// <param name="Path">Folder to create. Its parent must exist.</param>
internal readonly record struct CreateDirectoryRequest(VfsPath Path);
