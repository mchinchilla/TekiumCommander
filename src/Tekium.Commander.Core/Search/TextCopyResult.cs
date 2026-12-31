using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Search;

/// <summary>How copying a selection ended (docs/adr/0068).</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union TextCopyResult(TextCopied, TextTooLong, Unreadable, Unavailable, Failed, Cancelled);
