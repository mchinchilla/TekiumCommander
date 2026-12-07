using Tekium.Commander.Abstractions.Watching;

namespace Tekium.Commander.Abstractions.FileSystem;

/// <summary>
/// A provider that can say when a directory changes (docs/adr/0054, contract 0.16). Optional: a panel over one that
/// does not implement it lists again only when told to (Ctrl/Cmd+R, an operation, showing its tab). It says that
/// something changed, never what: the panel lists the directory again, so a lost or merged notice costs nothing.
/// </summary>
public interface IWatchableFileSystemProvider : IFileSystemProvider
{
    /// <summary>
    /// Starts watching the direct children of <paramref name="directory"/>: names added, removed or renamed, and
    /// their size, time or attributes. Called from the pool; it may block briefly while the OS sets the watch up.
    /// </summary>
    /// <param name="directory">Directory to watch.</param>
    /// <param name="changed">
    /// Called on any thread, possibly many times for one change and possibly briefly after the watch is disposed.
    /// Also called when the watch can no longer tell (an overflow, the directory itself gone): the caller lists again
    /// and finds out. Must return quickly.
    /// </param>
    /// <returns>On <see cref="DirectoryWatched"/> the caller owns the watch and disposes it to stop.</returns>
    WatchResult Watch(VfsPath directory, Action changed);
}
