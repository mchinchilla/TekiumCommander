using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Updates;

/// <summary>Whether the installer took over.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union UpdateApply(UpdateApplying, UpdateFailed);
