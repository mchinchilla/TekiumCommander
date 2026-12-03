namespace Tekium.Commander.App.Settings;

/// <summary>settings.json could not be written; the choice holds until the app closes.</summary>
/// <param name="Reason">For the log; never shown.</param>
internal readonly record struct SettingsNotSaved(string Reason);
