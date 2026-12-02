using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Core.Listing;

namespace Tekium.Commander.App.Panels;

/// <summary>Sort state of one column header: drives the arrow next to its label.</summary>
internal sealed partial class ColumnHeader(SortColumn column) : ObservableObject
{
    public SortColumn Column { get; } = column;

    [ObservableProperty]
    public partial bool IsAscending { get; private set; }

    [ObservableProperty]
    public partial bool IsDescending { get; private set; }

    public void Show(SortSpec spec)
    {
        bool mine = spec.Column == Column;
        IsAscending = mine && !spec.Descending;
        IsDescending = mine && spec.Descending;
    }
}
