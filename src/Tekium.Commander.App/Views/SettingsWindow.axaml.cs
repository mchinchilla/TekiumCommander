using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Views;

/// <summary>The Settings screen (docs/adr/0028): opens on the first choice, closes with Esc, Enter or Close.</summary>
internal sealed partial class SettingsWindow : Window
{
    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public SettingsWindow() => InitializeComponent();

    /// <param name="viewModel">The choices; shared with the main window, which applies them.</param>
    /// <param name="updates">The update options and their status; none hides them.</param>
    public SettingsWindow(SettingsViewModel viewModel, UpdatesViewModel? updates = null)
        : this()
    {
        DataContext = viewModel;
        UpdatesPanel.DataContext = updates;
        UpdatesLabel.IsVisible = UpdatesPanel.IsVisible = updates is not null;
        CloseButton.Click += (_, _) => Close();
        Opened += (_, _) => MaterialBox.Focus(NavigationMethod.Tab);
        Activated += OnActivated;
    }

    /// <summary>Back from a question asked over it: the keyboard returns here, not to the window behind.</summary>
    private void OnActivated(object? sender, EventArgs e)
    {
        if (FocusManager?.GetFocusedElement() is not Visual focused || TopLevel.GetTopLevel(focused) != this)
        {
            MaterialBox.Focus(NavigationMethod.Tab);
        }
    }
}
