using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Search;

/// <summary>How a search within a text document ended (docs/adr/0061).</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union TextFindResult(TextFindHit, TextNotFound, Unreadable, Unavailable, Failed, Cancelled);
