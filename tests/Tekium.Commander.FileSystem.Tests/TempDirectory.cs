using System.Runtime.Versioning;

namespace Tekium.Commander.FileSystem.Tests;

/// <summary>A real directory under the OS temp folder, removed on dispose.</summary>
internal sealed class TempDirectory : IDisposable
{
    private readonly List<string> _locked = [];

    public TempDirectory()
    {
        Path = System.IO.Directory.CreateTempSubdirectory("tekium-fs-").FullName;
    }

    public string Path { get; }

    public string File(string name, int bytes = 0)
    {
        string full = System.IO.Path.Combine(Path, name);
        System.IO.File.WriteAllBytes(full, new byte[bytes]);
        return full;
    }

    public string Directory(string name) => System.IO.Directory.CreateDirectory(System.IO.Path.Combine(Path, name)).FullName;

    /// <summary>Removes every permission from <paramref name="path"/>; restored on dispose so it can be deleted.</summary>
    [UnsupportedOSPlatform("windows")]
    public void Lock(string path)
    {
        System.IO.File.SetUnixFileMode(path, UnixFileMode.None);
        _locked.Add(path);
    }

    public void Dispose()
    {
        foreach (string path in _locked)
        {
            if (!OperatingSystem.IsWindows())
            {
                System.IO.File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        foreach (string path in System.IO.Directory.EnumerateFiles(Path))
        {
            System.IO.File.SetAttributes(path, FileAttributes.Normal);
        }

        System.IO.Directory.Delete(Path, recursive: true);
    }
}
