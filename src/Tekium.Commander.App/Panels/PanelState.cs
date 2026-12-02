using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Panels;

/// <summary>
/// What a panel is showing. One case per outcome the user can tell apart, so each gets its own message
/// (CLAUDE.md invariant 14). Switch on it exhaustively, never with <c>_</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union PanelState(
    PanelLoading, PanelReady, PanelPartial, PanelNotFound, PanelNotADirectory, PanelDenied, PanelUnreadable, PanelUnavailable, PanelFailed, PanelNoProvider);
