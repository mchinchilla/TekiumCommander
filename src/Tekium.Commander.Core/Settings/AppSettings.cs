namespace Tekium.Commander.Core.Settings;

/// <summary>What the user chose in Settings, kept in the data folder's settings.json (docs/adr/0028).</summary>
internal sealed record AppSettings(AppearanceSettings Appearance)
{
    public static AppSettings Default { get; } = new(AppearanceSettings.Default);
}
