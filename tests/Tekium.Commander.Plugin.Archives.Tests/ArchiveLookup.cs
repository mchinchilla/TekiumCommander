using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>The providers a test makes available to the archive provider.</summary>
internal sealed class ArchiveLookup(params IFileSystemProvider[] providers) : IFileSystemLookup
{
    public bool TryGet(string scheme, [NotNullWhen(true)] out IFileSystemProvider? provider)
    {
        provider = Array.Find(providers, p => string.Equals(p.Scheme, scheme, StringComparison.OrdinalIgnoreCase));
        return provider is not null;
    }
}
