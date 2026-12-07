namespace Tekium.Commander.Abstractions.Watching;

/// <summary>The directory is watched until <paramref name="Watch"/> is disposed.</summary>
/// <param name="Watch">Stops the notices when disposed.</param>
public readonly record struct DirectoryWatched(IDisposable Watch);
