using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// Opening a file in a viewer. One case per content model the app draws (docs/adr/0035 §2), then every expected I/O
/// result (CLAUDE.md invariant 3). Switch on it exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
public union OpenViewResult(TextView, ImageView, PageView, RichTextView, SheetView, SlideView, NotFound, NotAFile, Denied, Locked, Unreadable, Unavailable, Failed, Cancelled);
