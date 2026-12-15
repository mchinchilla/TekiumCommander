using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Where an operation is. Totals come from a first walk; they grow while it runs.</summary>
/// <param name="FilesDone">Entries finished, done or not.</param>
/// <param name="FilesTotal">Entries found by the walk.</param>
/// <param name="BytesDone">Bytes copied so far.</param>
/// <param name="BytesTotal">Bytes found by the walk.</param>
/// <param name="Current">Entry being handled.</param>
/// <param name="Scanning">Still walking: totals are not final.</param>
/// <param name="CurrentDone">Bytes done of the file in <paramref name="Current"/>, when <paramref name="CurrentTotal"/> is set.</param>
/// <param name="CurrentTotal">
/// Size of the file in <paramref name="Current"/>; 0 when there is no one file to follow: a folder, an operation that
/// does not count bytes per file, or several files at once (docs/adr/0024), whose bytes cannot be told apart.
/// </param>
/// <param name="Elapsed">
/// Time the operation has been working, from the engine's clock: since it started, less the time spent waiting for the
/// user to answer a question, which says nothing about how fast it goes. What a rate is measured against.
/// </param>
internal readonly record struct OperationProgress(
    int FilesDone, int FilesTotal, long BytesDone, long BytesTotal, VfsPath Current, bool Scanning,
    long CurrentDone = 0, long CurrentTotal = 0, TimeSpan Elapsed = default);
