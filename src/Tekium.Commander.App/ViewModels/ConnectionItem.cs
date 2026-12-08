using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// One server in the connections window's list (docs/adr/0052): its name, its address as the path bar shows it, and
/// whether it is in use now (docs/adr/0055).
/// </summary>
internal sealed partial class ConnectionItem(string name, VfsPath location) : ObservableObject
{
    /// <summary>What the user called it.</summary>
    public string Name { get; } = name;

    /// <summary>Where it opens.</summary>
    public VfsPath Location { get; } = location;

    /// <summary>The address, as typing it in the path bar would go there.</summary>
    public string Address => VfsPaths.Display(Location);

    /// <summary>Connected, connecting or only a panel there, in words; null when not in use.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInUse))]
    public partial string? State { get; set; }

    public bool IsInUse => State is not null;
}
