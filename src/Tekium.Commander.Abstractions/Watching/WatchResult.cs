using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Watching;

/// <summary>
/// Outcome of <see cref="FileSystem.IWatchableFileSystemProvider.Watch"/>. A directory not watched is still listed
/// and shown: the panel just does not follow it. Switch on it exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union WatchResult(DirectoryWatched, NotFound, Denied, Failed);
