using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.Views;

/// <summary>Find files, Alt+F7 (docs/adr/0059): one window at a time, beside the panels, not over them.</summary>
internal sealed partial class MainWindow
{
    private SearchWindow? _searchWindow;

    /// <summary>The open Find files window, if any (tests drive it).</summary>
    internal SearchWindow? Search => _searchWindow;

    private void OpenSearch()
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        if (_searchWindow is { } open)
        {
            open.Activate();
            return;
        }

        viewModel.Active.EndTypeAhead();
        var search = new SearchViewModel(viewModel.Strings, viewModel.Active.Catalog, () => viewModel.Active.Place);
        var window = new SearchWindow(search) { FlowDirection = FlowDirection };
        WindowLook.CopyShape(this, window);
        window.GoToRequested += async (_, result) =>
        {
            window.Close();
            await GoToAsync(result);
        };
        window.ViewRequested += async (_, result) => await ViewFileAsync(result.Path, search.SearchedText);
        window.FeedRequested += async (_, list) =>
        {
            window.Close();
            await viewModel.ShowFoundAsync(FoundFiles.Ensure(viewModel.Active.Catalog).Add(list));
        };
        window.Closed += (_, _) =>
        {
            _searchWindow = null;
            ActiveView.FocusRows();
        };
        _searchWindow = window;
        window.Show(this);
    }

    /// <summary>The active panel goes to the folder of what was found, cursor on it; a folder found is opened.</summary>
    private async Task GoToAsync(SearchResult result)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (VfsPaths.TryGetParent(result.Path, out VfsPath folder, out string? name) && name is not null)
        {
            await _viewModel.Active.GoToAsync(folder, name);
        }
        else
        {
            await _viewModel.Active.LoadAsync(result.Path);
        }

        ActiveView.FocusRows();
    }
}
