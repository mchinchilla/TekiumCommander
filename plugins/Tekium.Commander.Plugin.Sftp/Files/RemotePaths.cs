namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>Absolute POSIX paths on the server, as the VFS gives them: '/'-separated, no trailing separator.</summary>
internal static class RemotePaths
{
    /// <returns>Null for the root.</returns>
    public static string? Parent(string path)
    {
        int slash = path.AsSpan().LastIndexOf('/');
        return path.Length <= 1 || slash < 0 ? null : slash == 0 ? "/" : path[..slash];
    }

    public static string Name(string path) => path[(path.AsSpan().LastIndexOf('/') + 1)..];

    public static string Join(string folder, string name) => folder == "/" ? "/" + name : string.Concat(folder, "/", name);
}
