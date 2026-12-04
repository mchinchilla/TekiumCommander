using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>Drawing one page. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union PageRenderResult(PageRendered, Unreadable, Failed, Cancelled);
