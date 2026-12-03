using System.Diagnostics.CodeAnalysis;

namespace Tekium.Commander.App.Settings;

/// <summary>Outcome of writing settings.json.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union SettingsWrite(SettingsSaved, SettingsNotSaved);
