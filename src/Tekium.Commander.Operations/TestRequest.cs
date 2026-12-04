using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Read every entry of archives to its end, so a damaged one is found before it is needed (docs/adr/0042 §5).</summary>
/// <param name="Archives">The archive files.</param>
internal readonly record struct TestRequest(IReadOnlyList<VfsPath> Archives);
