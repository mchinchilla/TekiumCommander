using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.ViewModels;

/// <summary>One server in the connections window's list (docs/adr/0052): its name, and its address as the path bar shows it.</summary>
/// <param name="Name">What the user called it.</param>
/// <param name="Location">Where it opens.</param>
internal sealed record ConnectionItem(string Name, VfsPath Location)
{
    /// <summary>The address, as typing it in the path bar would go there.</summary>
    public string Address => VfsPaths.Display(Location);
}
