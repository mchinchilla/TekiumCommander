using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Updates;

/// <summary>When updates were last looked for.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union LastCheckRead(LastChecked, NeverChecked, LastCheckUnreadable);
