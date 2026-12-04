using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Core.Viewing;

/// <summary>F3 on a file (docs/adr/0035 §3). Every expected outcome is a case; switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ViewResult(ViewOpened, NoViewer, NoProvider, NotFound, NotAFile, Denied, Locked, Unreadable, Unavailable, Failed, Cancelled);
