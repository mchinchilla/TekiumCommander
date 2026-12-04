using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Abstractions.Prompts;
using Tekium.Commander.Abstractions.Viewing;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

public sealed class ArchivesModuleTests
{
    [Fact]
    public void RegistersZipAndTarAndOpensTheirFilesWithThem()
    {
        var registry = new RecordingRegistry();

        new ArchivesModule().Register(registry);

        Assert.Equal(["zip", "tar"], registry.Schemes);
        Assert.Equal([new ArchiveFormat(".zip", "zip"), new ArchiveFormat(".tar", "tar")], registry.Formats);
    }

    [Theory]
    [InlineData("zip", ".tar")]
    [InlineData("tar", ".zip")]
    public void DoesNotClaimASuffixWhoseSchemeBelongsToAnotherModule(string taken, string kept)
    {
        var registry = new RecordingRegistry { Taken = taken };

        new ArchivesModule().Register(registry);

        Assert.Equal([kept], registry.Formats.ConvertAll(f => f.Suffix));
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
