using System.Diagnostics.CodeAnalysis;
using Tekium.Commander.Abstractions.FileSystem;

namespace Tekium.Commander.Abstractions.Modules;

/// <summary>
/// The providers loaded right now, so an archive provider can read the file that holds the archive wherever it is.
/// Resolve on every use and never keep what it returns beyond one call: a kept provider pins the module that owns it,
/// and that module could not be unloaded (docs/adr/0016).
/// </summary>
public interface IFileSystemLookup
{
    /// <summary>The provider serving <paramref name="scheme"/>, if one is loaded.</summary>
    /// <param name="scheme">Scheme, case-insensitive.</param>
    /// <param name="provider">The provider when found.</param>
    /// <returns>Whether one is loaded.</returns>
    bool TryGet(string scheme, [NotNullWhen(true)] out IFileSystemProvider? provider);
}
