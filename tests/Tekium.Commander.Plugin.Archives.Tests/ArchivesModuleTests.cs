using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Abstractions.Packing;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Abstractions.Viewing;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

public sealed class ArchivesModuleTests
{
    [Fact]
    public async Task RegistersZipTarAndTarGzOpensTheirFilesWithThemAndPacksIntoThem()
    {
        var registry = new RecordingRegistry();
        var module = new ArchivesModule();

        module.Register(registry);
        await module.DisposeAsync();

        Assert.Equal(["zip", "tar", "targz"], registry.Schemes);
        Assert.Equal(
            [new ArchiveFormat(".zip", "zip"), new ArchiveFormat(".tar", "tar"), new ArchiveFormat(".tar.gz", "targz"), new ArchiveFormat(".tgz", "targz")],
            registry.Formats);
        Assert.Equal([(".zip", "ZIP"), (".tar", "TAR"), (".tar.gz", "TAR.GZ")], registry.Packers.ConvertAll(p => (p.Suffix, p.FormatName)));
    }

    [Theory]
    [InlineData("zip", new[] { ".tar", ".tar.gz", ".tgz" })]
    [InlineData("tar", new[] { ".zip", ".tar.gz", ".tgz" })]
    [InlineData("targz", new[] { ".zip", ".tar" })]
    public async Task DoesNotClaimASuffixWhoseSchemeBelongsToAnotherModule(string taken, string[] kept)
    {
        var registry = new RecordingRegistry { Taken = taken };
        var module = new ArchivesModule();

        module.Register(registry);
        await module.DisposeAsync();

        Assert.Equal(kept, registry.Formats.ConvertAll(f => f.Suffix));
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

        public IUserPrompts Prompts { get; } = new NoPrompts();

        public string? StorageDirectory => null;
    }

    private sealed class NoPrompts : IUserPrompts
    {
        public ValueTask<HostKeyAnswer> AskHostKeyAsync(HostKeyQuestion question, CancellationToken cancellationToken) => throw new InvalidOperationException("Archives ask nothing.");

        public ValueTask<SecretAnswer> AskSecretAsync(SecretQuestion question, CancellationToken cancellationToken) => throw new InvalidOperationException("Archives ask nothing.");
    }
}
