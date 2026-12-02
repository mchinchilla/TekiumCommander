using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Modules;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// One file panel. Depends on the port, never on System.IO (D5). Owns the listing it shows: a new listing replaces
/// the items source first and only then is the previous one disposed.
/// </summary>
internal sealed partial class PanelViewModel(ModuleCatalog catalog) : ObservableObject, IDisposable
{
    private CancellationTokenSource? _loading;
    private DirectoryListing? _listing;

    [ObservableProperty]
    public partial string Location { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial FileRowCollection Rows { get; private set; } = FileRowCollection.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial PanelStatus Status { get; private set; }

    /// <summary>Native error code for <see cref="PanelStatus.Error"/> and <see cref="PanelStatus.Partial"/>; 0 otherwise.</summary>
    [ObservableProperty]
    public partial int ErrorCode { get; private set; }

    public bool HasProblem => Status is PanelStatus.Error or PanelStatus.Partial;

    /// <summary>Lists <paramref name="path"/>, cancelling any listing still in flight.</summary>
    /// <param name="path">Directory to show.</param>
    /// <returns>Completion; never faults for I/O outcomes.</returns>
    public async Task LoadAsync(VfsPath path)
    {
        if (_loading is not null)
        {
            await _loading.CancelAsync();
            _loading.Dispose();
        }

        var loading = new CancellationTokenSource();
        _loading = loading;
        Location = path.Path;
        Status = PanelStatus.Loading;
        ErrorCode = 0;

        if (!catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider))
        {
            Trace.TraceWarning("panel: no provider for scheme '{0}'", path.Scheme);
            Show(null, PanelStatus.Error, 0);
            return;
        }

        ListResult result = await provider.ListAsync(path, loading.Token);
        if (!ReferenceEquals(_loading, loading))
        {
            // A newer navigation superseded this one: drop whatever came back.
            ListingOf(result)?.Dispose();
            return;
        }

        (DirectoryListing? listing, PanelStatus status, int code) = result switch
        {
            Listed listed => (listed.Listing, PanelStatus.Ready, 0),
            Incomplete partial => (partial.Listing, PanelStatus.Partial, partial.NativeErrorCode),
            NotFound => ((DirectoryListing?)null, PanelStatus.Error, 0),
            NotADirectory => (null, PanelStatus.Error, 0),
            Denied => (null, PanelStatus.Error, 0),
            Failed failed => (null, PanelStatus.Error, failed.NativeErrorCode),
            Cancelled => (null, PanelStatus.Loading, 0),
        };

        if (status != PanelStatus.Ready)
        {
            Trace.TraceWarning("panel: listing {0} ended as {1} (native {2})", path, result.Value?.GetType().Name, code);
        }

        if (result.Value is not Cancelled)
        {
            Show(listing, status, code);
        }
    }

    public void Dispose()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        Rows = FileRowCollection.Empty;
        _listing?.Dispose();
        _listing = null;
    }

    private static DirectoryListing? ListingOf(ListResult result) => result switch
    {
        Listed listed => listed.Listing,
        Incomplete partial => partial.Listing,
        NotFound or NotADirectory or Denied or Failed or Cancelled => null,
    };

    private void Show(DirectoryListing? listing, PanelStatus status, int code)
    {
        DirectoryListing? previous = _listing;
        _listing = listing;
        Rows = listing is null ? FileRowCollection.Empty : new FileRowCollection(listing);
        Status = status;
        ErrorCode = code;
        previous?.Dispose();
    }
}
