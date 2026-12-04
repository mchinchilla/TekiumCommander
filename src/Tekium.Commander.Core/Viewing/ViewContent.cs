using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Viewing;

/// <summary>What a viewer made of a file: one content model the app draws. Switch on it exhaustively, never with <c>_</c>.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union ViewContent(TextView, ImageView, PageView, RichTextView, SheetView, SlideView);
