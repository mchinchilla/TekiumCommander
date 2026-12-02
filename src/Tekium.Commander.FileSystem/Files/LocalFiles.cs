namespace Tekium.Commander.FileSystem.Files;

/// <summary>Picks the current OS's file operations.</summary>
internal static class LocalFiles
{
    public static ILocalFiles ForCurrentOs() => OperatingSystem.IsWindows() ? new WindowsFiles() : new UnixFiles();
}
