namespace Tekium.Commander.FileSystem.Files;

/// <summary>Picks the current OS's trash.</summary>
internal static class LocalTrash
{
    public static ILocalTrash ForCurrentOs(ILocalFiles files) =>
        OperatingSystem.IsMacOS() ? new MacTrash(files)
        : OperatingSystem.IsWindows() ? new NoLocalTrash()
        : new FreedesktopTrash(files, FreedesktopTrash.HomeTrashPath());
}
