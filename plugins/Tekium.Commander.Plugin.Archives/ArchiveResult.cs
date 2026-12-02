using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>What reaching an archive gave: its index, or why not. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ArchiveResult<T>(ArchiveOpened<T>, NotFound, NotAFile, Denied, Locked, Unreadable, Unavailable, Failed, Cancelled)
    where T : struct;
