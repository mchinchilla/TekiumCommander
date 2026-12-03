namespace Tekium.Commander.App.Updates;

/// <summary>The new version is on disk, ready to be installed.</summary>
/// <param name="Version">Its version.</param>
internal readonly record struct UpdateDownloaded(string Version);
