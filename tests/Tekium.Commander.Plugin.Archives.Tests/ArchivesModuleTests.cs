using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Abstractions.Packing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Abstractions.Viewing;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

public sealed class ArchivesModuleTests
{
    private static readonly string[] AllSuffixes = [".zip", ".tar", ".tar.gz", ".tgz", ".tar.bz2", ".tbz2", ".tbz", ".tar.xz", ".txz", ".7z", ".rar"];

    [Fact]
    public async Task RegistersEveryFormatOpensItsFilesWithItAndPacksIntoTheWritableOnes()
    {
        var registry = new RecordingRegistry();
        var module = new ArchivesModule();

        module.Register(registry);
        await module.DisposeAsync();

        Assert.Equal(["zip", "tar", "targz", "tarbz2", "tarxz", "7z", "rar"], registry.Schemes);
        Assert.Equal(
            [
                new ArchiveFormat(".zip", "zip"), new ArchiveFormat(".tar", "tar"),
                new ArchiveFormat(".tar.gz", "targz"), new ArchiveFormat(".tgz", "targz"),
                new ArchiveFormat(".tar.bz2", "tarbz2"), new ArchiveFormat(".tbz2", "tarbz2"), new ArchiveFormat(".tbz", "tarbz2"),
                new ArchiveFormat(".tar.xz", "tarxz"), new ArchiveFormat(".txz", "tarxz"),
                new ArchiveFormat(".7z", "7z"), new ArchiveFormat(".rar", "rar"),
            ],
            registry.Formats);
        Assert.Equal([(".zip", "ZIP"), (".tar", "TAR"), (".tar.gz", "TAR.GZ"), (".tar.bz2", "TAR.BZ2")], registry.Packers.ConvertAll(p => (p.Suffix, p.FormatName)));
    }

    [Theory]
    [InlineData("zip", new[] { ".zip" })]
    [InlineData("tar", new[] { ".tar" })]
    [InlineData("targz", new[] { ".tar.gz", ".tgz" })]
    [InlineData("7z", new[] { ".7z" })]
    public async Task DoesNotClaimASuffixWhoseSchemeBelongsToAnotherModule(string taken, string[] lost)
    {
        var registry = new RecordingRegistry { Taken = taken };
        var module = new ArchivesModule();

        module.Register(registry);
        await module.DisposeAsync();

        Assert.Equal([.. AllSuffixes.Except(lost)], registry.Formats.ConvertAll(f => f.Suffix));
    }

    private sealed class RecordingRegistry : IModuleRegistry
    {
        public string? Taken { get; init; }

        public List<string> Schemes { get; } = [];

        public List<ArchiveFormat> Formats { get; } = [];

        public IFileSystemLookup FileSystems { get; } = new ArchiveLookup();

        public RegistrationResult AddFileSystem(IFileSystemProvider provider)
        {
            if (provider.Scheme == Taken)
            {
                return new SchemeTaken(provider.Scheme, "other");
            }

            Schemes.Add(provider.Scheme);
            return new Registered();
        }

        public RegistrationResult AddArchiveFormat(ArchiveFormat format)
        {
            Formats.Add(format);
            return new Registered();
        }

        public RegistrationResult AddRemoteScheme(RemoteScheme scheme) => throw new InvalidOperationException("The archives module serves no remote scheme.");

        public List<IArchivePacker> Packers { get; } = [];

        public RegistrationResult AddPacker(IArchivePacker packer)
        {
            Packers.Add(packer);
            return new Registered();
        }

        public void AddViewer(IFileViewer viewer) => throw new InvalidOperationException("The archives module offers no viewer.");

        public void AddConnectionSource(Abstractions.Connections.IConnectionSource source) =>
            throw new InvalidOperationException("The archives module offers no server.");

        public RegistrationResult AddRemoteSessions(Abstractions.Connections.IRemoteSessions sessions) =>
            throw new InvalidOperationException("The archives module holds no session.");

        public IUserPrompts Prompts { get; } = new NoPrompts();

        public string? StorageDirectory => null;
    }

    private sealed class NoPrompts : IUserPrompts
    {
        public ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken) => throw new InvalidOperationException("Archives ask nothing.");

        public ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken) => throw new InvalidOperationException("Archives ask nothing.");
    }
}
