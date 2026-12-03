using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.Core.Settings;

/// <summary>Outcome of reading settings.json's text.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union SettingsParseResult(AppSettings, SettingsMalformed);
