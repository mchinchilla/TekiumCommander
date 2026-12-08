using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Settings;

/// <summary>A place the user keeps at hand (docs/adr/0056): on the disk, on a server or inside an archive.</summary>
/// <param name="Name">What the bar and the menu show; not empty.</param>
/// <param name="Location">Where it opens.</param>
internal sealed record SavedFavorite(string Name, VfsPath Location);
