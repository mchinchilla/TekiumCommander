using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Updates;

/// <summary>How downloading the new version ended.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union UpdateDownload(UpdateDownloaded, UpdateFailed, UpdateCancelled);
