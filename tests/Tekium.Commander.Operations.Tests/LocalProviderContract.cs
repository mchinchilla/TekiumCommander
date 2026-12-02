using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.FileSystem;

namespace Tekium.Commander.Operations.Tests;

/// <summary>The contract against the real disk, in a temporary folder.</summary>
public sealed class LocalProviderContract : ProviderContract, IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly IWritableFileSystemProvider _provider =
        (IWritableFileSystemProvider)new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());

    private protected override IWritableFileSystemProvider Provider => _provider;

    private protected override VfsPath At(string relative) => VfsPath.Local(_folder.Combine(relative));

    private protected override void LinkToFolder(string relative, string targetRelative) =>
        Directory.CreateSymbolicLink(_folder.Combine(relative), _folder.Combine(targetRelative));

    public void Dispose() => _folder.Dispose();
}
