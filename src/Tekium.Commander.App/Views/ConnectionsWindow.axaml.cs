using Avalonia.Controls;
using Avalonia.Input;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Views;

/// <summary>The saved servers (docs/adr/0052): opens on the list, or on the server field when there is none yet.</summary>
internal sealed partial class ConnectionsWindow : Window
{
    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public ConnectionsWindow() => InitializeComponent();

    public ConnectionsWindow(ConnectionsViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
        CloseButton.Click += (_, _) => Close();
        SavedList.DoubleTapped += (_, _) =>
        {
            if (viewModel.Selected is { } item)
            {
                viewModel.Connect(item);
            }
        };
        Opened += (_, _) =>
        {
            if (viewModel.Saved.Count > 0)
            {
                viewModel.Selected = viewModel.Saved[0];
                SavedList.Focus(NavigationMethod.Tab);
            }
            else
            {
                HostBox.Focus(NavigationMethod.Tab);
            }
        };
    }
}
