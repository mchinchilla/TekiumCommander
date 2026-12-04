using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Packing;

namespace Tekium.Commander.Core.Tests;

/// <summary>A packer that is only a suffix and a name: the catalog never writes with it.</summary>
internal sealed class FakePacker(string suffix, string formatName = "FAKE") : IArchivePacker
{
    public string Suffix { get; } = suffix;

    public string FormatName { get; } = formatName;

    public IArchiveWriter Create(IWriteHandle output) => throw new InvalidOperationException("The catalog never packs.");
}
