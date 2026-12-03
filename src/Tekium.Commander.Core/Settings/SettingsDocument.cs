namespace Tekium.Commander.Core.Settings;

/// <summary>settings.json as written: values are strings, so one the app does not know costs only that value.</summary>
internal sealed class SettingsDocument
{
    public int Version { get; set; }

    public AppearanceDocument? Appearance { get; set; }
}
