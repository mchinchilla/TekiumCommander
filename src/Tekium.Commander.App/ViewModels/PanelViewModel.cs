using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// One file panel. Depends on the port, never on System.IO (D5). Owns the listing and the sorted view it shows.
/// Listing and sorting run off the UI thread; a result that a newer navigation or re-sort superseded is dropped.
/// Order of release: the items source is replaced first, then the old view, then the old listing once no sort that
/// still reads it is running.
/// </summary>
internal sealed partial class PanelViewModel : ObservableObject, IDisposable
{
    private readonly ModuleCatalog _catalog;
    private readonly RowFormat _format;
    private readonly NavigationHistory _history = new();
    private CancellationTokenSource? _loading;
    private EarlyLoad? _early;
    private DirectoryListing? _listing;
    private SortedView? _view;
    private Task _viewWork = Task.CompletedTask;
    private Task _settled = Task.CompletedTask;
    private int _viewGeneration;
    private VfsPath _path;
    private PanelState _state;
    private SortSpec _sort = SortSpec.ByName;

    public PanelViewModel(ModuleCatalog catalog, RowFormat format)
    {
        _catalog = catalog;
        _format = format;
        _state = new PanelLoading();
        NameHeader.Show(_sort);
        format.Strings.LanguageChanged += (_, _) => Relabel();
    }

    /// <summary>Raised after new rows are shown and the selection is set, so the view can focus the cursor row.</summary>
    public event EventHandler? RowsShown;

    public Strings Strings => _format.Strings;

    public VfsPath Path => _path;

    [ObservableProperty]
    public partial string Location { get; set; } = string.Empty;

    [ObservableProperty]
    public partial FileRowCollection Rows { get; private set; } = FileRowCollection.Empty;

    /// <summary>Cursor row, -1 for none. Two-way with the list.</summary>
    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool ShowHidden { get; set; }

    /// <summary>Quick filter: a glob (<c>*.cs</c>) or a substring. Applies to files only.</summary>
    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    public ColumnHeader NameHeader { get; } = new(SortColumn.Name);

    public ColumnHeader ExtensionHeader { get; } = new(SortColumn.Extension);

    public ColumnHeader SizeHeader { get; } = new(SortColumn.Size);

    public ColumnHeader ModifiedHeader { get; } = new(SortColumn.Modified);

    public PanelState State
    {
        get => _state;
        private set
        {
            _state = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Message));
            OnPropertyChanged(nameof(HasProblem));
        }
    }

    /// <summary>What went wrong, in the current language; null when nothing did.</summary>
    public string? Message => _state switch
    {
        PanelLoading or PanelReady => null,
        PanelPartial partial => Strings.PanelErrorIncomplete(partial.NativeErrorCode),
        PanelNotFound => Strings.PanelErrorNotFound,
        PanelNotADirectory => Strings.PanelErrorNotADirectory,
        PanelDenied => Strings.PanelErrorDenied,
        PanelFailed failed => Strings.PanelErrorFailed(failed.NativeErrorCode),
        PanelNoProvider missing => Strings.PanelErrorNoProvider(missing.Scheme),
    };

    public bool HasProblem => Message is not null;

    public SortSpec Sort => _sort;

    /// <summary>Phases of the last completed navigation, for the startup probe.</summary>
    public LoadTiming LastLoad { get; private set; }

    /// <summary>Completes when the last re-sort or re-filter has been shown (or dropped). For tests and probes.</summary>
    public Task Settled => _settled;

    /// <summary>Lists <paramref name="path"/> and records it in the history.</summary>
    /// <returns>Completion; never faults for I/O outcomes.</returns>
    public Task LoadAsync(VfsPath path) => NavigateAsync(path, record: true);

    /// <summary>Enter on a row: into a folder, or up for "..". Files open in M3.</summary>
    [RelayCommand]
    public Task OpenSelectedAsync()
    {
        if ((uint)SelectedIndex >= (uint)Rows.Count)
        {
            return Task.CompletedTask;
        }

        FileRow row = Rows[SelectedIndex];
        if (row.IsParent)
        {
            return UpAsync();
        }

        return row.IsDirectory ? LoadAsync(VfsPaths.Child(_path, row.Name)) : Task.CompletedTask;
    }

    /// <summary>Backspace: to the parent, with the cursor on the folder just left.</summary>
    [RelayCommand]
    public Task UpAsync() =>
        VfsPaths.TryGetParent(_path, out VfsPath parent, out _) ? LoadAsync(parent) : Task.CompletedTask;

    [RelayCommand]
    public Task BackAsync() => _history.TryBack(out VfsPath path) ? NavigateAsync(path, record: false) : Task.CompletedTask;

    [RelayCommand]
    public Task ForwardAsync() => _history.TryForward(out VfsPath path) ? NavigateAsync(path, record: false) : Task.CompletedTask;

    /// <summary>Navigates to what the user typed in the path bar, in the current scheme.</summary>
    [RelayCommand]
    public Task GoToLocationAsync() =>
        Location.Length == 0 || Location == _path.Path ? Task.CompletedTask : LoadAsync(_path with { Path = Location });

    [RelayCommand]
    public Task SortByNameAsync() => SortByAsync(SortColumn.Name);

    [RelayCommand]
    public Task SortByExtensionAsync() => SortByAsync(SortColumn.Extension);

    [RelayCommand]
    public Task SortBySizeAsync() => SortByAsync(SortColumn.Size);

    [RelayCommand]
    public Task SortByModifiedAsync() => SortByAsync(SortColumn.Modified);

    /// <summary>Same column flips the direction; another column starts ascending.</summary>
    public Task SortByAsync(SortColumn column)
    {
        _sort = new SortSpec(column, column == _sort.Column && !_sort.Descending);
        foreach (ColumnHeader header in (ReadOnlySpan<ColumnHeader>)[NameHeader, ExtensionHeader, SizeHeader, ModifiedHeader])
        {
            header.Show(_sort);
        }

        OnPropertyChanged(nameof(Sort));
        return _settled = RefreshViewAsync();
    }

    public void Dispose()
    {
        if (_early is not null)
        {
            _early.Loading.Cancel();
            Discard(_early.Work, _early.Loading);
            _early = null;
        }

        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _viewGeneration++;
        Rows = FileRowCollection.Empty;
        Release(_view, _listing);
        _view = null;
        _listing = null;
    }

    partial void OnShowHiddenChanged(bool value) => _settled = RefreshViewAsync();

    partial void OnFilterTextChanged(string value) => _settled = RefreshViewAsync();

    private ViewFilter Filter => new(ShowHidden, NamePattern.Parse(FilterText));

    /// <summary>
    /// Startup: starts listing and sorting <paramref name="path"/> on the pool before the window exists, so the work
    /// overlaps the framework start. The next <see cref="LoadAsync"/> of the same path adopts it. Touches no observable
    /// state, so it may run before the UI thread does.
    /// </summary>
    public void LoadEarly(VfsPath path)
    {
        if (_early is not null || _loading is not null || !_catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider))
        {
            return;
        }

        // Ownership moves into _early: NavigateAsync adopts it as _loading, or Discard/Dispose dispose it.
#pragma warning disable CA2000
        var loading = new CancellationTokenSource();
#pragma warning restore CA2000
        _early = new EarlyLoad(path, _sort, ShowHidden, FilterText, loading, Fetch(provider, path, _sort, Filter, _format.Collation, loading.Token));
    }

    private async Task NavigateAsync(VfsPath path, bool record)
    {
        EarlyLoad? early = _early;
        _early = null;
        if (early is not null && (early.Path != path || early.Sort != _sort || early.ShowHidden != ShowHidden || early.FilterText != FilterText))
        {
            await early.Loading.CancelAsync();
            Discard(early.Work, early.Loading);
            early = null;
        }

        if (_loading is not null)
        {
            await _loading.CancelAsync();
            _loading.Dispose();
        }

        var loading = early?.Loading ?? new CancellationTokenSource();
        _loading = loading;
        string? focusName = VfsPaths.TryGetParent(_path, out VfsPath parent, out string? child) && parent == path ? child : null;
        Location = path.Path;
        State = new PanelLoading();

        IFileSystemProvider? provider = null;
        if (early is null && !_catalog.TryGetFileSystem(path.Scheme, out provider))
        {
            Trace.TraceWarning("panel: no provider for scheme '{0}'", path.Scheme);
            Arrive(path, record, null, null, new PanelNoProvider(path.Scheme), null);
            return;
        }

        (ListResult result, SortedView? view, long started, long listedAt) =
            await (early?.Work ?? Fetch(provider!, path, _sort, Filter, _format.Collation, loading.Token));
        long sorted = Stopwatch.GetTimestamp();
        if (!ReferenceEquals(_loading, loading))
        {
            // A newer navigation superseded this one: drop whatever came back.
            view?.Dispose();
            ListingOf(result)?.Dispose();
            return;
        }

        (DirectoryListing? listing, PanelState state) = result switch
        {
            Listed listed => ((DirectoryListing?)listed.Listing, (PanelState)new PanelReady()),
            Incomplete partial => (partial.Listing, new PanelPartial(partial.NativeErrorCode)),
            NotFound => (null, new PanelNotFound()),
            NotADirectory => (null, new PanelNotADirectory()),
            Denied => (null, new PanelDenied()),
            Failed failed => (null, new PanelFailed(failed.NativeErrorCode)),
            Cancelled => (null, new PanelLoading()),
        };

        if (result.Value is Cancelled)
        {
            return;
        }

        if (state.Value is not PanelReady)
        {
            Trace.TraceWarning("panel: listing {0} ended as {1}", path, result.Value?.GetType().Name);
        }

        Arrive(path, record, listing, view, state, focusName);
        LastLoad = new LoadTiming(started, listedAt, sorted, Stopwatch.GetTimestamp());
    }

    /// <summary>List and sort in one pool job: no hop through the UI thread between them (it may be rendering).</summary>
    private static Task<PanelFetch> Fetch(IFileSystemProvider provider, VfsPath path, SortSpec sort, ViewFilter filter, CompareInfo collation, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            long started = Stopwatch.GetTimestamp();
            ListResult result = await provider.ListAsync(path, cancellationToken).ConfigureAwait(false);
            long listed = Stopwatch.GetTimestamp();
            DirectoryListing? read = ListingOf(result);
            return new PanelFetch(result, read is null ? null : SortedView.Create(read, sort, filter, collation), started, listed);
        }, CancellationToken.None);

    /// <summary>Releases what an abandoned early load brings back, whenever it does.</summary>
    private static void Discard(Task<PanelFetch> work, CancellationTokenSource loading) =>
        _ = work.ContinueWith(
            done =>
            {
                loading.Dispose();
                if (done.IsCompletedSuccessfully)
                {
                    done.Result.View?.Dispose();
                    ListingOf(done.Result.Result)?.Dispose();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private void Arrive(VfsPath path, bool record, DirectoryListing? listing, SortedView? view, PanelState state, string? focusName)
    {
        if (record)
        {
            _history.Visit(path);
        }

        _path = path;
        Location = path.Path;
        _viewGeneration++;
        DirectoryListing? previousListing = _listing;
        SortedView? previousView = _view;
        _listing = listing;
        _view = view;
        Present(focusName);
        State = state;
        Release(previousView, previousListing);
    }

    private async Task RefreshViewAsync()
    {
        DirectoryListing? listing = _listing;
        if (listing is null)
        {
            return;
        }

        int generation = ++_viewGeneration;
        string? keep = (uint)SelectedIndex < (uint)Rows.Count ? Rows[SelectedIndex].Name : null;
        SortSpec sort = _sort;
        ViewFilter filter = Filter;
        Task<SortedView> work = Task.Run(() => SortedView.Create(listing, sort, filter, _format.Collation));
        // Every sort still running may read the current listing; Release waits for all of them, not just the last.
        _viewWork = _viewWork.IsCompleted ? work : Task.WhenAll(_viewWork, work);
        SortedView view = await work;
        if (generation != _viewGeneration)
        {
            view.Dispose();
            return;
        }

        SortedView? previous = _view;
        _view = view;
        Present(keep);
        previous?.Dispose();
    }

    /// <summary>Language switch: rows and status carry text, rebuild them over the same view.</summary>
    private void Relabel()
    {
        int selected = SelectedIndex;
        Present(null, selected);
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasProblem));
    }

    private void Present(string? focusName, int fallbackIndex = 0)
    {
        bool withParent = _listing is not null && VfsPaths.TryGetParent(_path, out _, out _);
        var rows = _listing is null ? FileRowCollection.Empty : new FileRowCollection(_listing, _view, withParent, _format);
        int target = focusName is null ? -1 : rows.IndexOfName(focusName);
        if (target < 0)
        {
            target = rows.Count == 0 ? -1 : Math.Clamp(fallbackIndex, 0, rows.Count - 1);
        }

        // The list clears its selection when the items source changes; set it again explicitly afterwards.
        SelectedIndex = -1;
        Rows = rows;
        SelectedIndex = target;
        Summary = Summarize();
        RowsShown?.Invoke(this, EventArgs.Empty);
    }

    private string Summarize()
    {
        if (_listing is null || _view is null)
        {
            return string.Empty;
        }

        int folders = 0;
        for (int i = 0; i < _view.Count; i++)
        {
            if (_listing[_view.ListingIndex(i)].IsDirectory)
            {
                folders++;
            }
        }

        return Strings.StatusSummary(Strings.StatusFolders(folders), Strings.StatusFiles(_view.Count - folders));
    }

    /// <summary>Disposes a replaced view and listing once no sort still reads the listing.</summary>
    private void Release(SortedView? view, DirectoryListing? listing)
    {
        view?.Dispose();
        if (listing is null)
        {
            return;
        }

        Task pending = _viewWork;
        if (pending.IsCompleted)
        {
            listing.Dispose();
        }
        else
        {
            _ = pending.ContinueWith(_ => listing.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static DirectoryListing? ListingOf(ListResult result) => result switch
    {
        Listed listed => listed.Listing,
        Incomplete partial => partial.Listing,
        NotFound or NotADirectory or Denied or Failed or Cancelled => null,
    };
}
