using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Viewing;

/// <summary>F3 from the window's point of view. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ViewerOpening(TextViewerReady, ImageViewerReady, PageViewerReady, RichTextViewerReady, SheetViewerReady, SlideViewerReady, ViewerProblem, ViewerNothing);
