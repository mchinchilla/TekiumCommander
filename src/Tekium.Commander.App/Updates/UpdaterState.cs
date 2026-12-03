using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Updates;

/// <summary>Whether this copy can update itself (docs/adr/0032).</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union UpdaterState(UpdatesNoFeed, UpdatesNotInstalled, UpdatesInstalled);
