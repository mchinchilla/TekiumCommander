using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Compare two files byte for byte (docs/adr/0062); the answer is in <see cref="OperationReport.Comparison"/>.</summary>
/// <param name="Left">The first file.</param>
/// <param name="Right">The second; on the same file system or another.</param>
internal readonly record struct CompareRequest(VfsPath Left, VfsPath Right);
