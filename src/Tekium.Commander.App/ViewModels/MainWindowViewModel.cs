using CommunityToolkit.Mvvm.ComponentModel;

namespace Tekium.Commander.App.ViewModels;

/// <summary>Root view model. One panel in M1; the second panel and focus switching arrive in M2.</summary>
internal sealed partial class MainWindowViewModel(PanelViewModel left) : ObservableObject
{
    public PanelViewModel Left { get; } = left;
}
