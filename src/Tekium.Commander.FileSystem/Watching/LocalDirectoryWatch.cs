using System.ComponentModel;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Watching;

namespace Tekium.Commander.FileSystem.Watching;

/// <summary>
/// One watched local directory (docs/adr/0054), over <see cref="FileSystemWatcher"/>: FSEvents on macOS, inotify on
/// Linux, ReadDirectoryChangesW on Windows. Every event, and every error, is the same notice: "list it again".
/// </summary>
internal sealed class LocalDirectoryWatch : IDisposable
{
    /// <summary>Names, folders, size, write time and attributes (hidden): what a panel row shows.</summary>
    private const NotifyFilters Shown =
        NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.Attributes;

    private readonly FileSystemWatcher _watcher;
    private readonly Action _changed;
    private volatile bool _disposed;

    private LocalDirectoryWatch(string directory, Action changed)
    {
        var watcher = new FileSystemWatcher(directory) { IncludeSubdirectories = false, NotifyFilter = Shown };
        _watcher = watcher;
        _changed = changed;
        watcher.Created += OnEvent;
        watcher.Deleted += OnEvent;
        watcher.Changed += OnEvent;
        watcher.Renamed += OnEvent;

        // An overflow lost events; the directory itself gone ends the watch: either way, listing again tells.
        watcher.Error += OnError;
    }

    /// <summary>Starts watching <paramref name="directory"/>, a local path.</summary>
    public static WatchResult Start(VfsPath directory, Action changed)
    {
        if (!Directory.Exists(directory.Path))
        {
            return new NotFound(directory);
        }

        LocalDirectoryWatch? watch = null;
        try
        {
            watch = new LocalDirectoryWatch(directory.Path, changed);
            watch._watcher.EnableRaisingEvents = true;
            var started = new DirectoryWatched(watch);
            watch = null;
            return started;
        }

        // FileSystemWatcher reports these outcomes only as exceptions: this is the one boundary that turns them into
        // results (CLAUDE.md invariant 3). The directory went away after the check above: the constructor says so with
        // ArgumentException, starting with FileNotFound/DirectoryNotFound.
        catch (Exception e) when (e is ArgumentException or FileNotFoundException or DirectoryNotFoundException)
        {
            return new NotFound(directory);
        }
        catch (UnauthorizedAccessException)
        {
            return new Denied(directory);
        }
        catch (Win32Exception e)
        {
            return new Failed(directory, e.NativeErrorCode);
        }
        catch (IOException e)
        {
            // Linux: no inotify instance or watch left (fs.inotify.max_user_*). On Unix the HResult is the errno; on
            // Windows the low word of HRESULT_FROM_WIN32 is the Win32 error.
            return new Failed(directory, e.HResult & 0xFFFF);
        }
        finally
        {
            watch?.Dispose();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _watcher.Dispose();
    }

    private void OnEvent(object sender, FileSystemEventArgs e) => Notify();

    private void OnError(object sender, ErrorEventArgs e) => Notify();

    private void Notify()
    {
        if (!_disposed)
        {
            _changed();
        }
    }
}
