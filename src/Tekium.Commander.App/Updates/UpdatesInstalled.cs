namespace Tekium.Commander.App.Updates;

/// <summary>An installed copy that can look for updates.</summary>
/// <param name="CurrentVersion">The version running, as packed.</param>
internal readonly record struct UpdatesInstalled(string CurrentVersion);
