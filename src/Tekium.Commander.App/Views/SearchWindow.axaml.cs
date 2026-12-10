using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Operations.Search;

namespace Tekium.Commander.App.Views;

/// <summary>Find files, Alt+F7 (docs/adr/0059). It searches; the main window goes to or views what it found.</summary>
internal sealed partial class SearchWindow : Window
{
    private readonly SearchViewModel? _viewModel;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public SearchWindow() => InitializeComponent();

    public SearchWindow(SearchViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        DataContext = viewModel;
        StartButton.Click += (_, _) => Start();
        NewButton.Click += (_, _) =>
        {
            viewModel.Clear();
            NamesBox.Focus(NavigationMethod.Tab);
            NamesBox.SelectAll();
        };
        GoToButton.Click += (_, _) => GoTo();
        ViewButton.Click += (_, _) => View();
        FeedButton.Click += (_, _) => Feed();
        ResultsList.DoubleTapped += (_, _) => GoTo();
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            NamesBox.Focus(NavigationMethod.Tab);
            NamesBox.SelectAll();
        };
        Closing += (_, _) => viewModel.Stop();
        Closed += (_, _) => viewModel.Detach();
    }

    /// <summary>Show the chosen result in the active panel, cursor on it; the window closes.</summary>
    public event EventHandler<SearchResult>? GoToRequested;

    /// <summary>Open the chosen file in the viewer, as F3 in a panel; the window stays.</summary>
    public event EventHandler<SearchResult>? ViewRequested;

    /// <summary>Show everything found as a folder, in a tab of its own (docs/adr/0060); the window closes.</summary>
    public event EventHandler<FoundList>? FeedRequested;

    private void Feed()
    {
        if (_viewModel?.Feed() is { } list)
        {
            FeedRequested?.Invoke(this, list);
        }
    }

    private async void Start()
    {
        if (_viewModel is null)
        {
            return;
        }

        bool starting = !_viewModel.IsSearching;
        _viewModel.StartOrStop();
        if (starting)
        {
            // Into the results once they are in, so Enter goes to the first one.
            await _viewModel.Settled;
            if (_viewModel.Results.Count > 0 && IsVisible)
            {
                FocusResults();
            }
        }
    }

    /// <summary>The keyboard on the chosen result's row: Enter then goes to it rather than searching again.</summary>
    internal void FocusResults()
    {
        int index = Math.Max(ResultsList.SelectedIndex, 0);
        ResultsList.ScrollIntoView(index);
        ResultsList.UpdateLayout();
        if (ResultsList.ContainerFromIndex(index) is Control row)
        {
            row.Focus(NavigationMethod.Directional);
        }
        else
        {
            ResultsList.Focus(NavigationMethod.Tab);
        }
    }

    private void GoTo()
    {
        if (_viewModel?.Selected is { } result)
        {
            GoToRequested?.Invoke(this, result);
        }
    }

    private void View()
    {
        if (_viewModel?.Selected is { IsDirectory: false } result)
        {
            ViewRequested?.Invoke(this, result);
        }
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when _viewModel?.IsSearching == true:
                e.Handled = true;
                _viewModel.Stop();
                break;
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
            case Key.F3 when e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                View();
                break;
            case Key.Enter when ResultsList.IsKeyboardFocusWithin:
                e.Handled = true;
                GoTo();
                break;
            default:
                break;
        }
    }
}
