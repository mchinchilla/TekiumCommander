using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Tekium.Commander.App.Dialogs;

namespace Tekium.Commander.App.Views;

/// <summary>Shows a <see cref="DialogViewModel"/> modally and closes with the answer.</summary>
internal sealed partial class DialogWindow : Window
{
    private readonly DialogViewModel? _viewModel;
    private readonly CancellationTokenRegistration _cancellation;

    /// <summary>Required by the XAML compiler and the previewer.</summary>
    public DialogWindow() => InitializeComponent();

    /// <param name="viewModel">The question.</param>
    /// <param name="cancellationToken">Closes the dialog with the cancel answer, e.g. when its operation is cancelled.</param>
    public DialogWindow(DialogViewModel viewModel, CancellationToken cancellationToken)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.Answered += OnAnswered;
        _cancellation = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => Close(default(DialogAnswer))));
        Activated += OnActivated;
        Closed += OnClosed;
    }

    /// <summary>
    /// On the first activation, not on Opened: activating the window restores focus, which would clear a selection
    /// made earlier. Selected, the suggestion is replaced by typing and kept by Enter.
    /// </summary>
    private void OnActivated(object? sender, EventArgs e)
    {
        Activated -= OnActivated;
        if (_viewModel is { HasInput: true })
        {
            InputBox.Focus(NavigationMethod.Tab);
            if (_viewModel.InputSelected is { } selected)
            {
                // Shift+F6 (docs/adr/0053): the name without its extension, so typing keeps ".txt".
                InputBox.SelectionStart = 0;
                InputBox.SelectionEnd = selected;
            }
            else
            {
                InputBox.SelectAll();
            }
        }
    }

    private void OnAnswered(object? sender, DialogAnswer answer) => Close(answer);

    private void OnClosed(object? sender, EventArgs e)
    {
        _cancellation.Dispose();
        if (_viewModel is not null)
        {
            _viewModel.Answered -= OnAnswered;
        }
    }
}
