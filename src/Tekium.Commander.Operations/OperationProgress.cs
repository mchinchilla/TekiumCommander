using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Where an operation is. Totals come from a first walk; they grow while it runs.</summary>
/// <param name="FilesDone">Entries finished, done or not.</param>
/// <param name="FilesTotal">Entries found by the walk.</param>
/// <param name="BytesDone">Bytes copied so far.</param>
/// <param name="BytesTotal">Bytes found by the walk.</param>
/// <param name="Current">Entry being handled.</param>
/// <param name="Scanning">Still walking: totals are not final.</param>
internal readonly record struct OperationProgress(int FilesDone, int FilesTotal, long BytesDone, long BytesTotal, VfsPath Current, bool Scanning);
