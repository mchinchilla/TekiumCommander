namespace Tekium.Commander.App.Updates;

/// <summary>A newer version is in the feed.</summary>
/// <param name="Version">Its version.</param>
/// <param name="Size">Bytes to download for the full package.</param>
internal readonly record struct UpdateAvailable(string Version, long Size);
