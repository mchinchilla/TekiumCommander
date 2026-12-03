using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Updates;

/// <summary>What looking in the feed found.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union UpdateCheck(UpdatesNoFeed, UpdatesNotInstalled, UpToDate, UpdateAvailable, UpdateFailed, UpdateCancelled);
