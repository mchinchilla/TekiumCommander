using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.ViewModels;

/// <summary>One favorite as the bar and the menu show it (docs/adr/0056).</summary>
/// <param name="Index">Its place in the list.</param>
/// <param name="Name">What the user calls it.</param>
/// <param name="Location">Where it opens.</param>
internal sealed record FavoriteItem(int Index, string Name, VfsPath Location)
{
    /// <summary>As the path bar would show it: the tooltip.</summary>
    public string Address { get; } = VfsPaths.Display(Location);

    /// <summary>On a server (its own, or an archive's there): drawn with the server glyph.</summary>
    public bool IsRemote { get; } = VfsPaths.ServerOf(Location) is not null;

    public bool IsLocal => !IsRemote;
}
