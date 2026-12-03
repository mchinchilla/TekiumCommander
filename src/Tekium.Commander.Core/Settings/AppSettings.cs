namespace Tekium.Commander.Core.Settings;

/// <summary>What the user chose, kept in the data folder's settings.json (docs/adr/0028, 0029).</summary>
internal sealed record AppSettings(AppearanceSettings Appearance)
{
    public static AppSettings Default { get; } = new(AppearanceSettings.Default);

    /// <summary>The UI language the user picked, as a culture name; null follows the system (docs/adr/0029).</summary>
    public string? Language { get; init; }

    /// <summary>Whether the panels show hidden entries.</summary>
    public bool ShowHidden { get; init; }
}
