using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Core.Settings;

namespace Tekium.Commander.App.Settings;

/// <summary>Outcome of reading settings.json. Every case but the first means the defaults.</summary>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "C# 15 union: consumed by exhaustive pattern matching, never compared. The analyzer predates unions.")]
internal union SettingsRead(AppSettings, SettingsMissing, SettingsUnreadable, SettingsMalformed);
