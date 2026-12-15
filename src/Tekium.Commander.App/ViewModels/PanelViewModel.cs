using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Operations;
using Tekium.Commander.Operations.Search;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// One file panel. Depends on the port, never on System.IO (D5). Owns the listing and the sorted view it shows.
/// Listing and sorting run off the UI thread; a result that a newer navigation or re-sort superseded is dropped.
/// Order of release: the items source is replaced first, then the old view, then the old listing once no sort that
/// still reads it is running.
/// </summary>
internal sealed partial class PanelViewModel : ObservableObject, IDisposable
{
    /// <summary>Whether every provider on the way to <paramref name="path"/> is still registered.</summary>
    private bool IsServed(VfsPath path)
    {
        for (VfsPath? at = path; at is { } current; at = current.Container?.File)
        {
            if (!_catalog.TryGetFileSystem(current.Scheme, out _))
            {
                return false;
            }
        }

        return true;
    }

    private readonly ModuleCatalog _catalog;
    private (AddressProblem Problem, string Typed)? _addressProblem;
    private readonly RowFormat _format;
    private readonly NavigationHistory _history = new();
    private CancellationTokenSource? _loading;
    private EarlyLoad? _early;
    private DirectoryListing? _listing;
    private SortedView? _view;
    private Task _viewWork = Task.CompletedTask;
    private Task _settled = Task.CompletedTask;
    private Task _completed = Task.CompletedTask;
    private int _viewGeneration;
    private VfsPath _path;
    private PanelState _state;
    private SortSpec _sort = SortSpec.ByName;

    /// <summary>Names marked for the next operation, only ever names the view shows (docs/adr/0014).</summary>
    private readonly HashSet<string> _marked = new(StringComparer.Ordinal);

    /// <summary>
    /// Folders measured with Space (docs/adr/0057), by name, in the folder shown. In memory only, and forgotten when the
    /// panel goes elsewhere or the folder is listed again on purpose (Ctrl/⌘+R, an operation): never a stale size.
    /// </summary>
    private readonly Dictionary<string, FolderSize> _folderSizes = new(StringComparer.Ordinal);

    /// <summary>Folders being measured now: Space again on one does not measure it twice.</summary>
    private readonly HashSet<string> _measuringNames = new(StringComparer.Ordinal);

    /// <summary>Stops every measurement of the folder shown when it is forgotten.</summary>
    private CancellationTokenSource? _measuring;

    private Task _measured = Task.CompletedTask;

    /// <summary>Text typed over the rows to jump to a name (docs/adr/0026).</summary>
    private readonly Core.Listing.TypeAhead _typing = new(Core.Listing.TypeAhead.DefaultPause);

    /// <summary>Set while typing ahead moves the cursor: any other move ends the search.</summary>
    private bool _jumping;

    /// <summary>A tab restored with its location but not listed yet: nothing is read until it is shown (docs/adr/0041).</summary>
    private bool _deferred;

    /// <summary>Its tab was closed: whatever still asks it to list (an operation ending) lists nothing.</summary>
    private bool _disposed;

    /// <summary>The OS watch on the folder shown, while it is on screen (docs/adr/0054).</summary>
    private PanelWatch? _watch;

    /// <summary>Its tab went off screen: it follows nothing until shown again, which lists it again anyway.</summary>
    private bool _offScreen;

    /// <summary>An operation of the app runs: it follows nothing, and the operation lists it again when it ends.</summary>
    private bool _held;

    /// <summary>It was following, or would have, when the hold began: it follows again when the hold ends.</summary>
    private bool _resume;

    private Task _followed = Task.CompletedTask;

    /// <summary>Every module loaded: file systems, remote schemes, archive formats.</summary>
    public ModuleCatalog Catalog => _catalog;

    /// <summary>Whether this panel shows what a search found (docs/adr/0060): entries of many folders, each under its whole path.</summary>
    public bool IsFound => _path.Scheme == FoundFileSystem.SchemeName;

    /// <summary>
    /// The folder this panel stands for where a real one is needed (a new search, a favorite, the saved tabs): its own,
    /// or for found files the folder their search started in.
    /// </summary>
    public VfsPath Place => IsFound && FoundFiles.In(_catalog) is { } found && found.TryGet(_path, out FoundList? list) ? list.Origin : _path;

    /// <summary>Whether <see cref="Place"/> is a real folder: not so for found files whose list is no longer kept.</summary>
    public bool HasPlace => Place.Scheme != FoundFileSystem.SchemeName;

    /// <summary>
    /// Where the entry listed here as <paramref name="name"/> is. Every operation, view and drag asks this, never joins
    /// the panel's path and the name: found files (docs/adr/0060) are listed away from where they live.
    /// </summary>
    public VfsPath EntryPath(string name) => EntryPath(_path, name);

    private VfsPath EntryPath(VfsPath folder, string name) =>
        folder.Scheme == FoundFileSystem.SchemeName && FoundFiles.In(_catalog) is { } found && found.TryResolve(folder, name, out VfsPath? real)
            ? real.Value
            : VfsPaths.Child(folder, name);

    public PanelViewModel(ModuleCatalog catalog, RowFormat format)
    {
        _catalog = catalog;
        _format = format;
        _state = new PanelLoading();
        NameHeader.Show(_sort);
        format.Strings.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Raised after new rows are shown and the selection is set, so the view can focus the cursor row.</summary>
    public event EventHandler? RowsShown;

    /// <summary>
    /// The rows just shown came from a change made outside (docs/adr/0054), not from the user: the view keeps where it
    /// was scrolled instead of bringing the cursor row into sight.
    /// </summary>
    public bool RowsShownForChange { get; private set; }

    /// <summary>Set while a listing for a change made outside is shown.</summary>
    private bool _showingChange;

    public Strings Strings => _format.Strings;

    /// <summary>The clock the pause between typed keys is measured with; tests move it by hand.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>
    /// A change outside lists the folder again once no notice has come for this long (docs/adr/0054): a burst (an
    /// unpack, a <c>git checkout</c>) is one listing, not one per file.
    /// </summary>
    public TimeSpan WatchQuiet { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// A burst that never pauses (a copy into the folder, a log written all the time) still lists again after this
    /// long, or after 20 times what the last listing took, whichever is longer, so listing takes at most 5% of the time.
    /// </summary>
    public TimeSpan WatchLongest { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// While an operation of the app runs (docs/adr/0054): every change is its own, and it lists both panels again when it
    /// ends, so following would only list twice; on Windows the watch's open handle could also stop it from renaming or
    /// deleting a folder above the one shown. When the hold ends, the operation's own listing starts a new watch.
    /// </summary>
    public bool HoldWatch
    {
        get => _held;
        set
        {
            if (_held == value)
            {
                return;
            }

            _held = value;
            if (value)
            {
                _resume |= _watch is not null;
                StopWatching();
            }
            else if (_resume && SynchronizationContext.Current is { } ui)
            {
                // After the operation's own listing has started, if it lists this panel at all (a test of archives, a
                // cancelled question do not): only then is one needed here.
                ui.Post(static state => ((PanelViewModel)state!).Resume(), this);
            }
        }
    }

    /// <summary>Whether the folder shown is followed for changes made outside (docs/adr/0054). For tests.</summary>
    public bool IsWatching => _watch is not null;

    /// <summary>Completes when the last change followed has been listed again. For tests.</summary>
    public Task Followed => _followed;

    /// <summary>What has been typed ahead, shown under the rows while the search lasts; empty otherwise.</summary>
    [ObservableProperty]
    public partial string TypedText { get; private set; } = string.Empty;

    /// <summary>No name starts with <see cref="TypedText"/>: the cursor stayed where it was.</summary>
    [ObservableProperty]
    public partial bool TypedMissing { get; private set; }

    /// <summary>
    /// Raised for every key the search takes, even when <see cref="TypedText"/> stays the same (the same letter again):
    /// the view restarts the indicator's wait on it.
    /// </summary>
    public event EventHandler? TypeAheadKey;

    /// <summary>Whether keys typed now still add to the search: there is text and no pause since the last key.</summary>
    public bool IsTypingAhead => _typing.IsActive(Now);

    private TimeSpan Now => Time.GetElapsedTime(0);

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
    public partial int MarkedCount { get; private set; }

    /// <summary>
    /// "3 selected" while anything is marked; with their total size once it is known, that is, once every marked folder
    /// has been measured (docs/adr/0057). Empty otherwise.
    /// </summary>
    public string MarkedSummary =>
        MarkedCount == 0 ? string.Empty
        : MarkedBytes() is { } bytes ? Strings.StatusMarkedSize(MarkedCount, _format.Size(bytes))
        : Strings.StatusMarked(MarkedCount);

    /// <summary>Completes when the measurements started so far have ended; for tests.</summary>
    internal Task Measured => _measured;

    public bool HasMarks => MarkedCount > 0;

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>The name its tab shows: the folder's own name, or the whole location at a root (docs/adr/0041).</summary>
    [ObservableProperty]
    public partial string TabTitle { get; private set; } = string.Empty;

    /// <summary>Whether its tab is the one its side shows.</summary>
    [ObservableProperty]
    public partial bool IsCurrentTab { get; set; }

    /// <summary>Restored with a location that nothing has listed yet (docs/adr/0041).</summary>
    public bool IsDeferred => _deferred;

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
            _addressProblem = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Message));
            OnPropertyChanged(nameof(HasProblem));
        }
    }

    /// <summary>What went wrong, in the current language; null when nothing did.</summary>
    public string? Message => _addressProblem is { } refused ? AddressProblemText.For(Strings, refused.Problem, refused.Typed) : _state switch
    {
        PanelLoading or PanelReady => null,
        PanelPartial partial => Strings.PanelErrorIncomplete(partial.NativeErrorCode),
        PanelNotFound => Strings.PanelErrorNotFound,
        PanelNotADirectory => Strings.PanelErrorNotADirectory,
        PanelDenied => Strings.PanelErrorDenied,
        PanelUnreadable unreadable => unreadable.Reason switch
        {
            UnreadableReason.Damaged => Strings.PanelErrorUnreadableDamaged,
            UnreadableReason.Encrypted => Strings.PanelErrorUnreadableEncrypted,
            UnreadableReason.Unsupported => Strings.PanelErrorUnreadableUnsupported,
            _ => throw new InvalidOperationException("Unknown unreadable reason."),
        },
        PanelUnavailable unavailable => UnavailableText.For(Strings, unavailable.Reason),
        PanelFailed failed => Strings.PanelErrorFailed(failed.NativeErrorCode),
        PanelNoProvider missing => Strings.PanelErrorNoProvider(missing.Scheme),
    };

    public bool HasProblem => Message is not null;

    public SortSpec Sort => _sort;

    /// <summary>Phases of the last completed navigation, for the startup probe.</summary>
    public LoadTiming LastLoad { get; private set; }

    /// <summary>Completes when the last re-sort or re-filter has been shown (or dropped). For tests and probes.</summary>
    public Task Settled => _settled;

    /// <summary>
    /// Completes when the full listing has replaced a names-only first look (or dropped it); already complete when the
    /// last navigation showed the full listing directly. For tests and probes.
    /// </summary>
    public Task Completed => _completed;

    /// <summary>
    /// Below this many entries a names-only first look is not shown: the full listing follows within a few ms, and
    /// showing both would blink the size and date columns (docs/adr/0012).
    /// </summary>
    internal const int ProvisionalMinimum = 10_000;

    /// <summary>
    /// Space, as in Total Commander: toggles the mark of the cursor row and, on a folder not measured yet, measures it in
    /// the background (docs/adr/0057). The size shows on the row and in the marked summary when it arrives.
    /// </summary>
    public void MarkAndMeasure()
    {
        MeasureCursorFolder();
        ToggleMarkAndMove(0);
    }

    /// <summary>
    /// Toggles the mark of the cursor row (never "..") and moves the cursor by <paramref name="step"/>, clamped:
    /// Insert and Shift+Down use +1, Shift+Up -1, Space 0.
    /// </summary>
    public void ToggleMarkAndMove(int step)
    {
        if ((uint)SelectedIndex >= (uint)Rows.Count)
        {
            return;
        }

        FileRow row = Rows[SelectedIndex];
        if (!row.IsParent)
        {
            if (!_marked.Remove(row.Name))
            {
                _marked.Add(row.Name);
            }

            row.IsMarked = _marked.Contains(row.Name);
            MarkedCount = _marked.Count;
        }

        SelectedIndex = Math.Clamp(SelectedIndex + step, 0, Rows.Count - 1);
    }

    /// <summary>
    /// Marks (or unmarks) every shown entry whose name matches (docs/adr/0050): + and −. Only what the view shows, so
    /// the filter and the hidden switch hold, and never "..". Folders only when asked, as in other commanders.
    /// One pass over the view: a string is made only for a name newly marked.
    /// </summary>
    /// <returns>How many entries changed.</returns>
    public int MarkMatching(MarkPattern pattern, bool mark, bool folders)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (_listing is null || _view is null)
        {
            return 0;
        }

        EndTypeAhead();
        int before = _marked.Count;
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _marked.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < _view.Count && (mark || _marked.Count > 0); i++)
        {
            ReadOnlySpan<char> name = _view.NameAt(i);
            if ((!folders && _listing[_view.ListingIndex(i)].IsDirectory) || !pattern.Matches(name))
            {
                continue;
            }

            if (mark)
            {
                lookup.Add(name);
            }
            else
            {
                lookup.Remove(name);
            }
        }

        Rows.RefreshRealizedMarks();
        MarkedCount = _marked.Count;
        return Math.Abs(_marked.Count - before);
    }

    /// <summary>
    /// Ctrl/Cmd+A (docs/adr/0050): marks every shown entry, folders included, as Total Commander and Finder do; never
    /// "..". A string is made only for a name not marked yet.
    /// </summary>
    public void MarkAll()
    {
        if (_view is null)
        {
            return;
        }

        EndTypeAhead();
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _marked.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < _view.Count; i++)
        {
            lookup.Add(_view.NameAt(i));
        }

        Rows.RefreshRealizedMarks();
        MarkedCount = _marked.Count;
    }

    /// <summary>
    /// * (docs/adr/0050): inverts the marks of every shown entry, folders included, as in Total Commander. ".." is not
    /// an entry of the view, so it is never marked.
    /// </summary>
    public void InvertMarks()
    {
        if (_view is null)
        {
            return;
        }

        EndTypeAhead();
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _marked.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < _view.Count; i++)
        {
            ReadOnlySpan<char> name = _view.NameAt(i);
            if (!lookup.Remove(name))
            {
                lookup.Add(name);
            }
        }

        Rows.RefreshRealizedMarks();
        MarkedCount = _marked.Count;
    }

    /// <summary>
    /// Adds <paramref name="text"/> to the search and moves the cursor to the first name starting with it, or to the
    /// next one when the same character is typed again (docs/adr/0026). The parent row is never a match.
    /// </summary>
    /// <returns>False when the text is not for the search (a control character); nothing changes.</returns>
    public bool TypeAhead(string text)
    {
        if (!_typing.Type(text, Now))
        {
            return false;
        }

        JumpToTyped();
        TypeAheadKey?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Removes the last typed character while the search lasts, and looks again.</summary>
    /// <returns>False when no search is under way: Backspace is then for going up.</returns>
    public bool TypeAheadBackspace()
    {
        if (!_typing.Backspace(Now))
        {
            EndTypeAhead();
            return false;
        }

        if (_typing.Query.Prefix.Length == 0)
        {
            EndTypeAhead();
        }
        else
        {
            JumpToTyped();
        }

        TypeAheadKey?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Ends the search and hides the indicator: Esc, or any other move of the cursor.</summary>
    public void EndTypeAhead()
    {
        _typing.Clear();
        TypedText = string.Empty;
        TypedMissing = false;
    }

    /// <summary>Hides the indicator once the pause has passed; the view calls it when its timer runs out.</summary>
    public void ExpireTypeAhead()
    {
        if (!_typing.IsActive(Now))
        {
            EndTypeAhead();
        }
    }

    /// <summary>
    /// Alt+Shift+Enter, as in Total Commander: measures every folder the view shows that has no size yet (docs/adr/0057).
    /// One after another, in the order shown, so a server gets one walk at a time; each size shows as it arrives. Links
    /// to folders are left out: their content lives elsewhere, and Space still measures one asked for by name.
    /// </summary>
    public void MeasureAllFolders()
    {
        if (_listing is null || _view is null || !_catalog.TryGetFileSystem(_path.Scheme, out IFileSystemProvider? provider))
        {
            return;
        }

        Dictionary<string, FolderSize>.AlternateLookup<ReadOnlySpan<char>> sizes = _folderSizes.GetAlternateLookup<ReadOnlySpan<char>>();
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> measuring = _measuringNames.GetAlternateLookup<ReadOnlySpan<char>>();
        var names = new List<string>();
        for (int i = 0; i < _view.Count; i++)
        {
            ReadOnlySpan<char> name = _view.NameAt(i);
            if (_listing[_view.ListingIndex(i)].Kind == FileEntryKind.Directory && !sizes.ContainsKey(name) && !measuring.Contains(name))
            {
                string kept = name.ToString();
                _measuringNames.Add(kept);
                names.Add(kept);
            }
        }

        if (names.Count == 0)
        {
            return;
        }

        _measuring ??= new CancellationTokenSource();
        _measured = Task.WhenAll(_measured, MeasureEachAsync(_path, names, _measuring.Token));
    }

    private async Task MeasureEachAsync(VfsPath parent, List<string> names, CancellationToken cancellationToken)
    {
        foreach (string name in names)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await MeasureAsync(name, EntryPath(parent, name), cancellationToken);
        }
    }

    private void MeasureCursorFolder()
    {
        if ((uint)SelectedIndex >= (uint)Rows.Count || !_catalog.TryGetFileSystem(_path.Scheme, out IFileSystemProvider? provider))
        {
            return;
        }

        FileRow row = Rows[SelectedIndex];
        if (!row.IsDirectory || row.IsParent || _folderSizes.ContainsKey(row.Name) || !_measuringNames.Add(row.Name))
        {
            return;
        }

        _measuring ??= new CancellationTokenSource();
        _measured = Task.WhenAll(_measured, MeasureAsync(row.Name, EntryPath(row.Name), _measuring.Token));
    }

    /// <summary>Measures off the UI thread; back on it, keeps and shows the size unless the folder was forgotten meanwhile.</summary>
    private async Task MeasureAsync(string name, VfsPath folder, CancellationToken cancellationToken)
    {
        // The folder's own file system: among found files (docs/adr/0060) it is not the panel's.
        if (!_catalog.TryGetFileSystem(folder.Scheme, out IFileSystemProvider? provider))
        {
            return;
        }

        FolderSizeResult result = await Task.Run(async () => await FolderSizer.MeasureAsync(provider, folder, cancellationToken), CancellationToken.None);
        if (cancellationToken.IsCancellationRequested || result.Value is not FolderSize size)
        {
            return;   // forgotten: _measuringNames was cleared with it
        }

        _measuringNames.Remove(name);
        _folderSizes[name] = size;
        Rows.ShowFolderSize(name, _format.FolderSize(size));
        OnPropertyChanged(nameof(MarkedSummary));
    }

    /// <summary>Drops every size measured here and stops the measurements still running.</summary>
    private void ForgetFolderSizes()
    {
        StopMeasuring();
        _folderSizes.Clear();
    }

    /// <summary>
    /// Stops the measurements still running, keeping the sizes already shown. Leaving the folder calls it before the new
    /// one is read: waiting for it to arrive let Alt+Shift+Enter start the next folder of the one being left.
    /// </summary>
    private void StopMeasuring()
    {
        if (_measuring is not null)
        {
            _measuring.Cancel();
            _measuring.Dispose();
            _measuring = null;
        }

        _measuringNames.Clear();
    }

    /// <summary>
    /// What the marked entries add up to: files from the listing, folders as measured. Null while a marked folder has
    /// no size yet: a partial sum would read as the whole. One pass over the view, stopping once every mark is found.
    /// </summary>
    private long? MarkedBytes()
    {
        if (_listing is null || _view is null)
        {
            return null;
        }

        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _marked.GetAlternateLookup<ReadOnlySpan<char>>();
        Dictionary<string, FolderSize>.AlternateLookup<ReadOnlySpan<char>> sizes = _folderSizes.GetAlternateLookup<ReadOnlySpan<char>>();
        long bytes = 0;
        int found = 0;
        for (int i = 0; i < _view.Count && found < _marked.Count; i++)
        {
            ReadOnlySpan<char> name = _view.NameAt(i);
            if (!lookup.Contains(name))
            {
                continue;
            }

            found++;
            ref readonly FileEntry entry = ref _listing[_view.ListingIndex(i)];
            if (!entry.IsDirectory)
            {
                bytes += entry.Size;
            }
            else if (sizes.TryGetValue(name, out FolderSize size))
            {
                bytes += size.Bytes;
            }
            else
            {
                return null;
            }
        }

        return bytes;
    }

    /// <summary>
    /// Shift+F2 and Alt+Shift+F2 (docs/adr/0063): compares the files the two panels show, by name, without marking
    /// anything yet. Null unless each panel shows one whole folder fully read: a names-only first look has no sizes or
    /// dates yet, and a listing cut short by an error would make what it misses look one-sided.
    /// </summary>
    /// <param name="left">The left panel.</param>
    /// <param name="right">The right panel.</param>
    /// <param name="byContent">Leave the pairs of the same size to be read (§6), in <see cref="FolderComparePlan.Pairs"/>.</param>
    public static FolderComparePlan? PlanFolders(PanelViewModel left, PanelViewModel right, bool byContent)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.WholeFolder() is not { } a || right.WholeFolder() is not { } b)
        {
            return null;
        }

        FolderComparison result = FolderComparer.Compare(a.Listing, a.View, b.Listing, b.View, byContent);
        var plan = new FolderComparePlan(left._path, right._path) { Same = result.Same };
        Names(a.View, result.LeftMarks, plan.Left);
        Names(b.View, result.RightMarks, plan.Right);
        foreach (UnsurePair pair in result.Unsure)
        {
            string leftName = a.View.NameAt(pair.Left).ToString();
            string rightName = b.View.NameAt(pair.Right).ToString();
            plan.Unsure.Add((leftName, rightName, pair.Newer));
            plan.Pairs.Add(new ComparePair(left.EntryPath(leftName), right.EntryPath(rightName)));
            plan.Bytes += a.Listing[a.View.ListingIndex(pair.Left)].Size;
        }

        return plan;
    }

    /// <summary>
    /// Marks exactly the shown entries named in <paramref name="names"/> and nothing else (docs/adr/0063): the marks
    /// before are replaced. A name the view no longer shows is left out.
    /// </summary>
    public void MarkOnly(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        EndTypeAhead();
        _marked.Clear();
        if (_view is not null && names.Count > 0)
        {
            var wanted = new HashSet<string>(names, StringComparer.Ordinal);
            HashSet<string>.AlternateLookup<ReadOnlySpan<char>> find = wanted.GetAlternateLookup<ReadOnlySpan<char>>();
            for (int i = 0; i < _view.Count && _marked.Count < wanted.Count; i++)
            {
                if (find.TryGetValue(_view.NameAt(i), out string? name))
                {
                    _marked.Add(name);
                }
            }
        }

        Rows.RefreshRealizedMarks();
        MarkedCount = _marked.Count;
        OnPropertyChanged(nameof(MarkedSummary));   // as many marks as before can still be other files, of other sizes
    }

    /// <summary>
    /// Unmarks the entry at <paramref name="path"/>, if this panel still lists it marked: an operation's source, done.
    /// Ignored once the panel shows another folder.
    /// </summary>
    public void Unmark(VfsPath path)
    {
        if (_marked.Count == 0)
        {
            return;
        }

        string? name = null;
        if (IsFound)
        {
            // Found files live away from the list (docs/adr/0060): only the list knows which of its names this is.
            foreach (string marked in _marked)
            {
                if (EntryPath(marked) == path)
                {
                    name = marked;
                    break;
                }
            }
        }
        else if (VfsPaths.TryGetParent(path, out VfsPath parent, out string? child) && parent == _path)
        {
            name = child;
        }

        if (name is null || !_marked.Remove(name))
        {
            return;
        }

        Rows.UnmarkRealized(name);
        MarkedCount = _marked.Count;
    }

    public void ClearMarks()
    {
        _marked.Clear();
        Rows.UnmarkRealized();
        MarkedCount = 0;
    }

    /// <summary>
    /// What a drag from the row at <paramref name="rowIndex"/> carries (docs/adr/0058): the marked entries when that row
    /// is one of them, or else that row alone, as in Total Commander. Null on "..".
    /// </summary>
    public DraggedEntries? DragSelection(int rowIndex)
    {
        if ((uint)rowIndex >= (uint)Rows.Count || Rows[rowIndex] is not { IsParent: false } pressed)
        {
            return null;
        }

        if (!pressed.IsMarked || _marked.Count == 0 || _view is null || _listing is null)
        {
            VfsPath path = EntryPath(pressed.Name);
            return new DraggedEntries(this, [path], pressed.IsDirectory ? [path] : []);
        }

        var paths = new List<VfsPath>(_marked.Count);
        var folders = new List<VfsPath>();
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _marked.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < _view.Count && paths.Count < _marked.Count; i++)
        {
            if (!lookup.TryGetValue(_view.NameAt(i), out string? name))
            {
                continue;
            }

            VfsPath path = EntryPath(name);
            paths.Add(path);
            if (_listing[_view.ListingIndex(i)].IsDirectory)
            {
                folders.Add(path);
            }
        }

        return new DraggedEntries(this, paths, folders);
    }

    /// <summary>
    /// What an operation acts on, snapshotted now: the marked entries in view order, or else the cursor row ("..":
    /// nothing).
    /// </summary>
    public IReadOnlyList<VfsPath> Selection()
    {
        if (_marked.Count > 0 && _view is not null)
        {
            var paths = new List<VfsPath>(_marked.Count);
            HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _marked.GetAlternateLookup<ReadOnlySpan<char>>();
            for (int i = 0; i < _view.Count && paths.Count < _marked.Count; i++)
            {
                if (lookup.TryGetValue(_view.NameAt(i), out string? name))
                {
                    paths.Add(EntryPath(name));
                }
            }

            return paths;
        }

        return (uint)SelectedIndex < (uint)Rows.Count && Rows[SelectedIndex] is { IsParent: false } row
            ? [EntryPath(row.Name)]
            : [];
    }

    /// <summary>What Shift+F6 renames (docs/adr/0053): the row under the cursor, file or folder, marks aside; null on "..".</summary>
    public FileRow? CursorRow() =>
        (uint)SelectedIndex < (uint)Rows.Count && Rows[SelectedIndex] is { IsParent: false } row ? row : null;

    /// <summary>What F3 shows: the file under the cursor, marks aside; null on "..", a folder or an empty panel (docs/adr/0035).</summary>
    public VfsPath? CursorFile() =>
        (uint)SelectedIndex < (uint)Rows.Count && Rows[SelectedIndex] is { IsParent: false, IsDirectory: false } row
            ? EntryPath(row.Name)
            : null;

    /// <summary>
    /// The file under the cursor when Enter should hand it to the application the system associates with it
    /// (docs/adr/0048): a file on the local disk, outside any archive, that no module opens as a folder. Null otherwise:
    /// a folder, "..", an archive, or a file inside an archive or on a server, which the system cannot reach by path.
    /// </summary>
    public VfsPath? LaunchableFile() =>
        CursorFile() is { } file
        && string.Equals(file.Scheme, VfsPath.LocalScheme, StringComparison.OrdinalIgnoreCase)
        && file.Container is null
        && !_catalog.TryGetArchiveScheme(Rows[SelectedIndex].Name, out _)
            ? file
            : null;

    /// <summary>
    /// Lists the current folder again, after an operation changed it: no history entry, marks kept where their
    /// entries remain, cursor on <paramref name="focus"/> or else on the same name, or else at the same position.
    /// </summary>
    public Task ReloadAsync(string? focus = null)
    {
        ForgetFolderSizes();   // listed again on purpose: whatever changed, a size measured before may be wrong now
        string? keep = focus ?? ((uint)SelectedIndex < (uint)Rows.Count ? Rows[SelectedIndex].Name : null);
        return NavigateAsync(_path, record: false, keep, Math.Max(SelectedIndex, 0));
    }

    /// <summary>Lists <paramref name="path"/> and records it in the history.</summary>
    /// <returns>Completion; never faults for I/O outcomes.</returns>
    public Task LoadAsync(VfsPath path) => NavigateAsync(path, record: true);

    /// <summary>Lists <paramref name="folder"/>, recorded in the history, with the cursor on <paramref name="name"/>: Find files' Go to file (docs/adr/0059).</summary>
    public Task GoToAsync(VfsPath folder, string name) => NavigateAsync(folder, record: true, focus: name);

    /// <summary>
    /// A new panel for a new tab (docs/adr/0041): same order, same hidden-files choice, its own history and marks. It
    /// lists nothing until told to.
    /// </summary>
    public PanelViewModel Twin()
    {
        var twin = new PanelViewModel(_catalog, _format) { Time = Time, ShowHidden = ShowHidden, WatchQuiet = WatchQuiet, WatchLongest = WatchLongest, HoldWatch = HoldWatch };
        twin.UseSort(_sort);
        return twin;
    }

    /// <summary>
    /// A restored tab not on screen: it keeps <paramref name="path"/> and shows its name, and reads nothing, nor connects
    /// anywhere, until <see cref="ShowTabAsync"/> (docs/adr/0041).
    /// </summary>
    public void Defer(VfsPath path)
    {
        _deferred = true;
        _path = path;
        OnPropertyChanged(nameof(Path));
        Location = VfsPaths.Display(path);
        TabTitle = TitleOf(path);
    }

    /// <summary>
    /// Its tab comes on screen: a restored one lists its location, or the nearest folder above it that still exists; any
    /// other lists its folder again, keeping cursor and marks, since nothing told it what changed meanwhile.
    /// </summary>
    public Task ShowTabAsync()
    {
        if (!_deferred)
        {
            // Still on its way there: the listing in flight is already fresh.
            return _state.Value is PanelLoading ? Task.CompletedTask : ReloadAsync();
        }

        if (IsServed(_path))
        {
            return OpenNearestAsync(_path);
        }

        // Its plugin is not there (no longer installed, or unloaded): where an unloaded one would have left it.
        (VfsPath folder, string? focus) = UnservedTarget();
        return NavigateAsync(folder, record: true, focus);
    }

    /// <summary>
    /// Lists <paramref name="path"/>, or the nearest folder above it that exists (docs/adr/0041): a saved tab whose
    /// folder was deleted opens at its parent. Asks nothing up front, so a dead mount costs no wait before the window.
    /// </summary>
    public async Task OpenNearestAsync(VfsPath path)
    {
        await NavigateAsync(path, record: false);
        while (_state.Value is PanelNotFound && !_disposed && VfsPaths.TryGetParent(path, out VfsPath parent, out _))
        {
            path = parent;
            await NavigateAsync(path, record: false);
        }

        if (!_disposed)
        {
            _history.Visit(_path);
        }
    }

    /// <summary>Whether every module <paramref name="path"/> needs is loaded: a startup tab waits for its plugin.</summary>
    public bool CanServe(VfsPath path) => IsServed(path);

    /// <summary>
    /// Enter on a row: into a folder, up for "..", or into a file a module opens as a folder (an archive, matched by
    /// name only: no plugin code runs for other files; docs/adr/0016).
    /// </summary>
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

        if (row.IsDirectory)
        {
            return LoadAsync(EntryPath(row.Name));
        }

        return _catalog.TryGetArchiveScheme(row.Name, out string? scheme)
            ? LoadAsync(VfsPath.Inside(EntryPath(row.Name), scheme))
            : Task.CompletedTask;
    }

    /// <summary>
    /// When nothing serves this panel's location any more (its plugin was unloaded): to the folder holding the
    /// outermost archive, with the cursor on it, or home when the server itself is no longer served (docs/adr/0020, 0022).
    /// </summary>
    /// <returns>Completion; nothing to do while the location is served.</returns>
    public Task LeaveUnservedAsync()
    {
        if (_path.Scheme is null || IsServed(_path))
        {
            return Task.CompletedTask;
        }

        (VfsPath target, string? focus) = UnservedTarget();

        // A tab not on screen only changes where it will open: unloading a plugin lists nothing for it (docs/adr/0041).
        if (_deferred)
        {
            Defer(target);
            return Task.CompletedTask;
        }

        return NavigateAsync(target, record: true, focus);
    }

    /// <summary>
    /// Its server is being disconnected (docs/adr/0055): home, so nothing here connects to it again. A tab not on screen
    /// only changes where it will open.
    /// </summary>
    public Task LeaveServerAsync()
    {
        VfsPath home = VfsPath.Local(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (_deferred)
        {
            Defer(home);
            return Task.CompletedTask;
        }

        return NavigateAsync(home, record: true);
    }

    /// <summary>Out of an archive to the folder holding it, if that folder is still served; off a server, home.</summary>
    private (VfsPath Folder, string? Focus) UnservedTarget()
    {
        VfsPath file = _path;
        while (file.Container is { } container)
        {
            file = container.File;
        }

        return file != _path && _catalog.TryGetFileSystem(file.Scheme, out _) && VfsPaths.TryGetParent(file, out VfsPath folder, out string? name)
            ? (folder, name)
            : (VfsPath.Local(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), null);
    }

    /// <summary>Backspace: to the parent, with the cursor on the folder just left.</summary>
    [RelayCommand]
    public Task UpAsync() =>
        IsFound ? (HasPlace ? LoadAsync(Place) : Task.CompletedTask)   // out of the found files, to where their search started
        : VfsPaths.TryGetParent(_path, out VfsPath parent, out _) ? LoadAsync(parent) : Task.CompletedTask;

    [RelayCommand]
    public Task BackAsync() => _history.TryBack(out VfsPath path) ? NavigateAsync(path, record: false) : Task.CompletedTask;

    [RelayCommand]
    public Task ForwardAsync() => _history.TryForward(out VfsPath path) ? NavigateAsync(path, record: false) : Task.CompletedTask;

    /// <summary>Navigates to what the user typed in the path bar: inside the current archive or out of it (docs/adr/0016).</summary>
    [RelayCommand]
    public Task GoToLocationAsync()
    {
        if (Location.Length == 0 || Location == VfsPaths.Display(_path))
        {
            return Task.CompletedTask;
        }

        return VfsPaths.FromTyped(_path, Location, new AddressDefaults(Environment.UserName, _catalog)) switch
        {
            TypedPath typed => LoadAsync(typed.Path),
            AddressRejected rejected => Refuse(rejected.Problem),
        };
    }

    /// <summary>Stays where it is; the bar keeps the text to fix, the panel says why (docs/adr/0022).</summary>
    private Task Refuse(AddressProblem problem)
    {
        _addressProblem = (problem, Location);
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasProblem));
        return Task.CompletedTask;
    }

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
        UseSort(new SortSpec(column, column == _sort.Column && !_sort.Descending));
        return _settled = RefreshViewAsync();
    }

    private void UseSort(SortSpec sort)
    {
        _sort = sort;
        foreach (ColumnHeader header in (ReadOnlySpan<ColumnHeader>)[NameHeader, ExtensionHeader, SizeHeader, ModifiedHeader])
        {
            header.Show(_sort);
        }

        OnPropertyChanged(nameof(Sort));
    }

    public void Dispose()
    {
        _disposed = true;
        ForgetFolderSizes();
        StopWatching();
        _format.Strings.LanguageChanged -= OnLanguageChanged;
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

    partial void OnMarkedCountChanged(int value)
    {
        OnPropertyChanged(nameof(MarkedSummary));
        OnPropertyChanged(nameof(HasMarks));
    }

    /// <summary>
    /// Off screen it stops following: a hidden tab costs no watch, and showing it lists it again (docs/adr/0041). On
    /// screen again, the listing that follows starts a new watch.
    /// </summary>
    partial void OnIsCurrentTabChanged(bool value)
    {
        _offScreen = !value;
        if (!value)
        {
            StopWatching();
        }
    }

    partial void OnSelectedIndexChanged(int value)
    {
        if (!_jumping)
        {
            EndTypeAhead();
        }
    }

    /// <summary>Looks the typed text up in the view shown now: never a row index kept from an older one.</summary>
    private void JumpToTyped()
    {
        TypeAheadQuery query = _typing.Query;
        TypedText = query.Prefix;
        int offset = Rows.HasParentRow ? 1 : 0;
        if (_view is not { } view || Rows.Count - offset != view.Count)
        {
            TypedMissing = true;
            return;
        }

        int current = SelectedIndex - offset;
        int start = query.Cycle ? current + 1 : 0;
        int found = view.FindByPrefix(query.Prefix, start);
        TypedMissing = found < 0;
        if (found >= 0)
        {
            _jumping = true;
            SelectedIndex = found + offset;
            _jumping = false;
        }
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
        if (_disposed || _early is not null || _loading is not null || !_catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider))
        {
            return;
        }

        // Ownership moves into _early: NavigateAsync adopts it as _loading, or Discard/Dispose dispose it.
#pragma warning disable CA2000
        var loading = new CancellationTokenSource();
#pragma warning restore CA2000
        _early = new EarlyLoad(path, _sort, ShowHidden, FilterText, loading, Fetch(provider, path, _sort, Filter, _format.Collation, namesFirst: true, watch: true, loading.Token));
    }

    /// <summary>Lists <paramref name="path"/> and shows it, unless a newer navigation supersedes it.</summary>
    /// <param name="path">Folder to list.</param>
    /// <param name="record">Whether it goes into the history.</param>
    /// <param name="focus">Name for the cursor; by default the folder just left, when going up.</param>
    /// <param name="fallbackIndex">Cursor row when that name is not there.</param>
    /// <param name="follow">
    /// Listing again for a change made outside (docs/adr/0054), which the user did not ask for: the full listing at once
    /// (no names-only first look whose sizes and dates would blink), and the cursor kept where it is when the listing
    /// arrives, not where it was when it was asked for.
    /// </param>
    private async Task NavigateAsync(VfsPath path, bool record, string? focus = null, int fallbackIndex = 0, bool follow = false)
    {
        if (_disposed)
        {
            return;
        }

        _deferred = false;
        if (path != _path)
        {
            StopMeasuring();   // the walks belong to the folder being left
        }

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

        // A location typed in the bar and not sent: a listing nobody asked for leaves it there.
        string? typed = follow && Location != VfsPaths.Display(_path) ? Location : null;
        string? focusName = focus ?? (VfsPaths.TryGetParent(_path, out VfsPath parent, out string? child) && parent == path ? child : null);
        Location = VfsPaths.Display(path);
        State = new PanelLoading();

        _completed = Task.CompletedTask;
        if (!_catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider))
        {
            Trace.TraceWarning("panel: no provider for scheme '{0}'", path.Scheme);
            Arrive(path, record, null, null, new PanelNoProvider(path.Scheme), null, 0, null);
            return;
        }

        // The folder already followed keeps its watch; any other gets one, started before it is read.
        bool watch = !_offScreen && !_held && _watch?.Path != path;
        PanelFetch fetch = await (early?.Work ?? Fetch(provider, path, _sort, Filter, _format.Collation, namesFirst: !follow, watch, loading.Token));
        if (follow)
        {
            focusName = (uint)SelectedIndex < (uint)Rows.Count ? Rows[SelectedIndex].Name : null;
            fallbackIndex = Math.Max(SelectedIndex, 0);
        }

        _showingChange = follow;
        bool shown = Show(fetch, path, record, focusName, loading, fallbackIndex);
        _showingChange = false;
        if (typed is not null && _path == path)
        {
            Location = typed;
        }

        if (!shown)
        {
            return;
        }

        LastLoad = new LoadTiming(fetch.Started, fetch.Listed, fetch.Sorted, Stopwatch.GetTimestamp(), fetch.Provisional);
        if (fetch.Provisional)
        {
            _completed = CompleteAsync(provider, path, loading);
        }
    }

    /// <summary>
    /// Second phase of a names-first navigation: the full listing replaces the first look, cursor kept by name.
    /// A re-sort or re-filter made meanwhile is applied again over the full listing.
    /// </summary>
    private async Task CompleteAsync(IFileSystemProvider provider, VfsPath path, CancellationTokenSource loading)
    {
        int generation = _viewGeneration;
        PanelFetch fetch = await Fetch(provider, path, _sort, Filter, _format.Collation, namesFirst: false, watch: false, loading.Token);
        string? keep = (uint)SelectedIndex < (uint)Rows.Count ? Rows[SelectedIndex].Name : null;
        bool resort = generation != _viewGeneration;
        if (Show(fetch, path, record: false, keep, loading, Math.Max(SelectedIndex, 0)) && resort)
        {
            _settled = RefreshViewAsync();
        }
    }

    /// <summary>Presents what a fetch brought back, unless a newer navigation superseded it or it was cancelled.</summary>
    /// <returns>True when it was presented.</returns>
    private bool Show(PanelFetch fetch, VfsPath path, bool record, string? focusName, CancellationTokenSource loading, int fallbackIndex)
    {
        ListResult result = fetch.Result;
        if (!ReferenceEquals(_loading, loading))
        {
            // A newer navigation superseded this one: drop whatever came back.
            fetch.View?.Dispose();
            ListingOf(result)?.Dispose();
            fetch.Watch?.Dispose();
            return false;
        }

        (DirectoryListing? listing, PanelState state) = result switch
        {
            Listed listed => ((DirectoryListing?)listed.Listing, (PanelState)new PanelReady()),
            Incomplete partial => (partial.Listing, new PanelPartial(partial.NativeErrorCode)),
            NotFound => (null, new PanelNotFound()),
            NotADirectory => (null, new PanelNotADirectory()),
            Denied => (null, new PanelDenied()),
            Unreadable unreadable => (null, new PanelUnreadable(unreadable.Reason)),
            Unavailable unavailable => (null, new PanelUnavailable(unavailable.Reason)),
            Failed failed => (null, new PanelFailed(failed.NativeErrorCode)),
            Cancelled => (null, new PanelLoading()),
        };

        if (result.Value is Cancelled)
        {
            fetch.Watch?.Dispose();
            return false;
        }

        if (state.Value is not PanelReady)
        {
            Trace.TraceWarning("panel: listing {0} ended as {1}", path, result.Value?.GetType().Name);
        }

        Arrive(path, record, listing, fetch.View, state, focusName, fallbackIndex, fetch.Watch);
        return true;
    }

    /// <summary>
    /// List and sort in one pool job: no hop through the UI thread between them (it may be rendering).
    /// <paramref name="namesFirst"/>: ask for names first and keep them as a provisional first look when the directory is
    /// large and the order needs no metadata; otherwise go on to the full listing in the same job (docs/adr/0012).
    /// </summary>
    /// <paramref name="watch"/>: start following the folder first (docs/adr/0054), so a change made while it is read
    /// is not lost between the listing and the watch.
    private static Task<PanelFetch> Fetch(IFileSystemProvider provider, VfsPath path, SortSpec sort, ViewFilter filter, CompareInfo collation, bool namesFirst, bool watch, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            long started = Stopwatch.GetTimestamp();
            PanelWatch? watching = watch && !cancellationToken.IsCancellationRequested ? PanelWatch.Start(provider, path) : null;
            bool provisional = false;
            ListResult result;
            if (namesFirst)
            {
                result = await provider.ListNamesAsync(path, cancellationToken).ConfigureAwait(false);
                if (ListingOf(result) is { HasPendingMetadata: true } names)
                {
                    provisional = names.Count >= ProvisionalMinimum && (sort.Column is SortColumn.Name or SortColumn.Extension);
                    if (!provisional)
                    {
                        names.Dispose();
                        result = await provider.ListAsync(path, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            else
            {
                result = await provider.ListAsync(path, cancellationToken).ConfigureAwait(false);
            }

            long listed = Stopwatch.GetTimestamp();
            DirectoryListing? read = ListingOf(result);
            SortedView? view = read is null ? null : SortedView.Create(read, sort, filter, collation);
            return new PanelFetch(result, view, started, listed, Stopwatch.GetTimestamp(), provisional, watching);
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
                    done.Result.Watch?.Dispose();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private void Arrive(VfsPath path, bool record, DirectoryListing? listing, SortedView? view, PanelState state, string? focusName, int fallbackIndex, PanelWatch? watch)
    {
        Follow(path, listing is not null, watch);
        if (record)
        {
            _history.Visit(path);
        }

        if (path != _path)
        {
            _marked.Clear();
            ForgetFolderSizes();
        }

        _path = path;
        OnPropertyChanged(nameof(Path));
        Location = VfsPaths.Display(path);
        TabTitle = TitleOf(path);
        _viewGeneration++;
        DirectoryListing? previousListing = _listing;
        SortedView? previousView = _view;
        _listing = listing;
        _view = view;
        KeepVisibleMarks();
        Present(focusName, fallbackIndex);
        State = state;
        Release(previousView, previousListing);
    }

    /// <summary>
    /// After a listing: keeps the watch on the same folder, adopts the one started with it, or stops following when
    /// nothing was listed (a folder gone, refused) or the panel went off screen meanwhile.
    /// </summary>
    private void Follow(VfsPath path, bool listed, PanelWatch? watch)
    {
        if (watch is null)
        {
            if (!listed || _watch?.Path != path)
            {
                StopWatching();
            }

            // Listed during a hold: it follows this folder once the hold ends.
            _resume |= _held && listed && !_offScreen && _catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider)
                && provider is IWatchableFileSystemProvider;
            return;
        }

        StopWatching();
        if (listed && !_offScreen && !_held && !_disposed && SynchronizationContext.Current is { } ui)
        {
            _resume = false;
            _watch = watch;
            watch.Attach(ui, OnWatchSignal);
        }
        else
        {
            watch.Dispose();
        }
    }

    private void StopWatching()
    {
        _watch?.Dispose();
        _watch = null;
    }

    /// <summary>The hold ended and nothing has listed this panel since: list it, which starts following again.</summary>
    private void Resume()
    {
        if (!_held && _resume && !_disposed && !_offScreen && _watch is null && _state.Value is PanelReady or PanelPartial)
        {
            _resume = false;
            _followed = RelistAsync();
        }
    }

    /// <summary>The first notice of the watch, on the UI thread.</summary>
    private void OnWatchSignal(PanelWatch watch)
    {
        if (!ReferenceEquals(_watch, watch) || watch.Following)
        {
            return;
        }

        watch.Following = true;
        _followed = FollowChangesAsync(watch);
    }

    /// <summary>
    /// Waits for the burst of notices to pause, then lists the folder again as a reload does: cursor and marks kept, and a
    /// location typed in the bar and not yet sent left there. Not while a navigation is under way or a search is typed
    /// over the rows, which the listing would end.
    /// </summary>
    private async Task FollowChangesAsync(PanelWatch watch)
    {
        long first = Time.GetTimestamp();
        TimeSpan longest = LastLoad.Started == 0 ? WatchLongest : TimeSpan.FromTicks(Math.Max(WatchLongest.Ticks, 20 * Stopwatch.GetElapsedTime(LastLoad.Started, LastLoad.Presented).Ticks));
        int seen = watch.Changes;
        while (true)
        {
            await Task.Delay(WatchQuiet, Time);
            if (!ReferenceEquals(_watch, watch))
            {
                return;
            }

            int now = watch.Changes;
            bool paused = now == seen || Time.GetElapsedTime(first) >= longest;
            seen = now;
            bool busy = _state.Value is PanelLoading || IsTypingAhead;
            if (paused && !busy)
            {
                break;
            }
        }

        await RelistAsync();
    }

    /// <summary>
    /// Lists the folder again for a change made outside, as nobody asked for it (docs/adr/0054); if it is gone, opens the
    /// nearest one above. A new watch comes with the new listing, started before it is read: the notice may have been
    /// the end of the old one (the folder deleted, even if made again since under the same name; an overflow), and a
    /// watch that ended says nothing more.
    /// </summary>
    private async Task RelistAsync()
    {
        StopWatching();
        VfsPath at = _path;
        await NavigateAsync(_path, record: false, follow: true);

        // The folder itself is gone: to the nearest one above that is still there, as a restored tab does.
        if (_state.Value is PanelNotFound && _path == at && !_disposed && VfsPaths.TryGetParent(at, out VfsPath parent, out _))
        {
            await OpenNearestAsync(parent);
        }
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
        KeepVisibleMarks();
        Present(keep);
        previous?.Dispose();
    }

    /// <summary>Language switch: rows and status carry text, rebuild them over the same view.</summary>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (IsFound)
        {
            TabTitle = TitleOf(_path);   // "Find: *.zip" is catalog text
        }

        Relabel();
    }

    /// <summary>The folder's name; at a root, where there is none, the location as shown (or the server's host).</summary>
    private string TitleOf(VfsPath path) =>
        FoundFiles.In(_catalog) is { } found && found.TryGet(path, out FoundList? list) ? Strings.SearchTab(list.Title)
        : VfsPaths.TryGetParent(path, out _, out string? name) && !string.IsNullOrEmpty(name) ? name
        : path.Authority is { } server && path.Container is null ? server.Host
        : VfsPaths.Display(path);

    private void Relabel()
    {
        int selected = SelectedIndex;
        Present(null, selected);
        OnPropertyChanged(nameof(MarkedSummary));
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasProblem));
    }

    private void Present(string? focusName, int fallbackIndex = 0)
    {
        bool withParent = _listing is not null && VfsPaths.TryGetParent(_path, out _, out _);
        var rows = _listing is null ? FileRowCollection.Empty : new FileRowCollection(_listing, _view, withParent, _format, _marked, _folderSizes);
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
        RowsShownForChange = _showingChange;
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

    /// <summary>
    /// Drops marks whose entries the view no longer shows (gone, filtered out, hidden): an operation must never act on
    /// what the user cannot see. One pass over the view, no string per row.
    /// </summary>
    private void KeepVisibleMarks()
    {
        if (_marked.Count > 0)
        {
            if (_view is null)
            {
                _marked.Clear();
            }
            else
            {
                var visible = new HashSet<string>(_marked.Count, StringComparer.Ordinal);
                HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _marked.GetAlternateLookup<ReadOnlySpan<char>>();
                for (int i = 0; i < _view.Count && visible.Count < _marked.Count; i++)
                {
                    if (lookup.TryGetValue(_view.NameAt(i), out string? name))
                    {
                        visible.Add(name);
                    }
                }

                _marked.IntersectWith(visible);
            }
        }

        MarkedCount = _marked.Count;
    }

    /// <summary>The listing and view of the folder shown, when it is all there: see <see cref="PlanFolders"/>.</summary>
    private (DirectoryListing Listing, SortedView View)? WholeFolder() =>
        !IsFound && _state.Value is PanelReady && _listing is { HasPendingMetadata: false } listing && listing.Path == _path
        && _view is { } view
            ? (listing, view)
            : null;

    /// <summary>The names of the rows flagged in <paramref name="marks"/>, by view position, into <paramref name="names"/>.</summary>
    private static void Names(SortedView view, bool[] marks, List<string> names)
    {
        for (int i = 0; i < marks.Length; i++)
        {
            if (marks[i])
            {
                names.Add(view.NameAt(i).ToString());
            }
        }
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
        NotFound or NotADirectory or Denied or Unreadable or Unavailable or Failed or Cancelled => null,
    };
}
