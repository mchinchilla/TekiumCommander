using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Plugin.Archives;

/// <summary>What reading an archive's directory (or headers) gave. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ArchiveParseResult<T>(ArchiveParsed<T>, Unreadable, Unavailable, Failed, Cancelled)
    where T : struct;
