using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.FileSystem;
using Tekium.Commander.FileSystem.Files;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// The contract against the real disk, in a temporary folder. On Linux the home trash is redirected inside it; macOS
/// has no such switch, so its tests use the real trash and always put back what they took.
/// </summary>
public sealed class LocalProviderContract : TrashProviderContract, IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly IWritableFileSystemProvider _provider;

    public LocalProviderContract()
    {
        Func<ILocalFiles, ILocalTrash>? trash = OperatingSystem.IsLinux()
            ? files => new FreedesktopTrash(files, _folder.Combine(".home-trash"))
            : null;
        _provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs(), trash: trash);
    }

    private protected override IWritableFileSystemProvider Provider => _provider;

    private protected override string? NoTrash => OperatingSystem.IsWindows() ? "No Windows trash yet (docs/adr/0013)." : null;

    private protected override VfsPath At(string relative) => VfsPath.Local(_folder.Combine(relative));

    private protected override void LinkToFolder(string relative, string targetRelative) =>
        Directory.CreateSymbolicLink(_folder.Combine(relative), _folder.Combine(targetRelative));

    private protected override void LinkToFile(string relative, string targetRelative) =>
        File.CreateSymbolicLink(_folder.Combine(relative), _folder.Combine(targetRelative));

    public void Dispose() => _folder.Dispose();
}
