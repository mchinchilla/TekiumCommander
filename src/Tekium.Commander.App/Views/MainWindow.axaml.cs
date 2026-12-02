using Avalonia.Controls;
using Tekium.Commander.App.Startup;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Views;

internal sealed partial class MainWindow : Window
{
    private readonly MainWindowViewModel? _viewModel;
    private readonly StartupOptions? _options;

    /// <summary>Required by the XAML compiler and the previewer. The app always uses the injected constructor.</summary>
    public MainWindow() => InitializeComponent();

    public MainWindow(MainWindowViewModel viewModel, StartupOptions options)
        : this()
    {
        _viewModel = viewModel;
        _options = options;
        DataContext = viewModel;
        Opened += OnOpened;
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        Opened -= OnOpened;
        if (_viewModel is null || _options is null)
        {
            return;
        }

        await _viewModel.Left.LoadAsync(_options.InitialPath);
        FirstRenderProbe.Report(this, _options, _viewModel.Left);
    }
}
