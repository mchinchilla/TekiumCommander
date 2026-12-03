namespace Tekium.Commander.App.Settings;

/// <summary>settings.json exists but cannot be read (permissions, a folder in its place): the defaults.</summary>
/// <param name="Reason">For the log; never shown.</param>
internal readonly record struct SettingsUnreadable(string Reason);
