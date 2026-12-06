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
        OfferedList.DoubleTapped += (_, _) =>
        {
            if (viewModel.SelectedOffered is { } item)
            {
                viewModel.Connect(item);
            }
        };
        Opened += async (_, _) =>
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

            // A source reads a small local file; closing the window before it answers only drops the answer.
            await viewModel.LoadOfferedAsync(CancellationToken.None);
            OfferedLoaded = true;
        };
    }

    /// <summary>The offered servers are in (tests wait for it).</summary>
    public bool OfferedLoaded { get; private set; }
}
