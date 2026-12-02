using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Plugin.Sftp.Files;
using Tekium.Commander.Plugin.Sftp.Sessions;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>
/// The contract against a real OpenSSH server in Docker, each test in a folder of its own. No trash: a server has none.
/// Skipped, never passed, when Docker is missing.
/// </summary>
public sealed class SftpProviderContract(SftpServerFixture server) : ProviderContract, IClassFixture<SftpServerFixture>, IAsyncLifetime
{
    private readonly string _folder = SshTestServer.Home + "/" + Guid.NewGuid().ToString("N");
    private SftpSessions? _sessions;
    private SftpFileSystem? _provider;

    private protected override IWritableFileSystemProvider Provider => _provider ?? throw new InvalidOperationException();

    public async ValueTask InitializeAsync()
    {
        _sessions = new SftpSessions(server.Connector);
        _provider = new SftpFileSystem(_sessions);
        Assert.IsType<DirectoryCreated>((await _provider.CreateDirectoryAsync(Folder(""), Token)).Value);
    }

    public async ValueTask DisposeAsync()
    {
        if (_sessions is not null)
        {
            await _sessions.DisposeAsync();
        }
    }

    private protected override VfsPath At(string relative) => Folder("/" + relative);

    private protected override void LinkToFolder(string relative, string targetRelative) =>
        server.Server.Exec("ln", "-s", _folder + "/" + targetRelative, _folder + "/" + relative);

    private protected override void LinkToFile(string relative, string targetRelative) => LinkToFolder(relative, targetRelative);

    private VfsPath Folder(string rest) => new VfsPath(SftpModuleScheme, _folder + rest) { Authority = server.Authority };

    private const string SftpModuleScheme = "sftp";
}
