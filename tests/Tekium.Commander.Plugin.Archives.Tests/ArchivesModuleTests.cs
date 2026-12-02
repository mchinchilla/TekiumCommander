using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

public sealed class ArchivesModuleTests
{
    [Fact]
    public void RegistersTheZipSchemeAndOpensZipFilesWithIt()
    {
        var registry = new RecordingRegistry();

        new ArchivesModule().Register(registry);

        Assert.Equal(["zip"], registry.Schemes);
        Assert.Equal([new ArchiveFormat(".zip", "zip")], registry.Formats);
    }

    [Fact]
    public void DoesNotClaimZipFilesWhenTheSchemeBelongsToAnotherModule()
    {
        var registry = new RecordingRegistry { SchemeTaken = true };

        new ArchivesModule().Register(registry);

        Assert.Empty(registry.Formats);
    }

    private sealed class RecordingRegistry : IModuleRegistry
    {
        public bool SchemeTaken { get; init; }

        public List<string> Schemes { get; } = [];

        public List<ArchiveFormat> Formats { get; } = [];

        public IFileSystemLookup FileSystems { get; } = new ArchiveLookup();

        public RegistrationResult AddFileSystem(IFileSystemProvider provider)
        {
            if (SchemeTaken)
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
    }
}
