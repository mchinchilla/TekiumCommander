namespace Tekium.Commander.Core.Settings;

/// <summary>settings.json is not settings: expected (a hand edit gone wrong); the app uses the defaults.</summary>
/// <param name="Reason">For the log; never shown.</param>
internal readonly record struct SettingsMalformed(string Reason);
