using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>A file grew or shrank while it was being packed: what went in would not be the file (docs/adr/0042 §1).</summary>
/// <param name="Path">The file.</param>
internal readonly record struct ChangedWhilePacked(VfsPath Path);
