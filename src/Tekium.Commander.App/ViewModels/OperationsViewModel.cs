using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Operations;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Packing;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.Operations;
using Tekium.Commander.Operations.Comparing;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// F5–F8 and undo: asks what it needs, queues the operation, shows its progress, reloads both panels and reports what
/// went wrong (docs/adr/0013, 0014). Runs on the UI thread; the engine runs on the pool.
/// </summary>
internal sealed partial class OperationsViewModel : ObservableObject
{
    private readonly OperationQueue _queue;
    private readonly ModuleCatalog _catalog;
    private readonly Strings _strings;
    private readonly RowFormat _format;
    private readonly ReportText _report;
    private Task _settled = Task.CompletedTask;
    private int _running;

    /// <summary>A file's own bar shows from this size: a smaller one goes by before the bar could be read.</summary>
    public const long FileBarMinimum = 32L << 20;

    /// <summary>How often speed and time left change on screen: more often, they flicker and nobody reads them.</summary>
    private static readonly TimeSpan RateRefresh = TimeSpan.FromSeconds(1);

    public OperationsViewModel(OperationQueue queue, ModuleCatalog catalog, RowFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        _queue = queue;
        _catalog = catalog;
        _format = format;
        _strings = format.Strings;
        _report = new ReportText(_strings);
    }

    /// <summary>What modules ask the user (a server key, a password); the window attaches to answer.</summary>
    public PromptRelay ModulePrompts => _catalog.Prompts;

    /// <summary>What a pack leaves out as it starts (docs/adr/0047); Settings provides it. Nothing until set.</summary>
    public Func<PackExclusions> ExcludeFromPacks { get; set; } = static () => PackExclusions.None;

    /// <summary>Set by the window once it exists; tests script it. Without it nothing that needs an answer runs.</summary>
    public IOperationPrompts? Prompts { get; set; }

    /// <summary>
    /// Shows two files that differ side by side, line by line (docs/adr/0064); false when either is not text, and the
    /// comparison says what it found instead. Set by the window; nothing until set.
    /// </summary>
    public Func<VfsPath, VfsPath, Task<bool>>? OpenDiff { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string ProgressTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ProgressText { get; private set; } = string.Empty;

    /// <summary>0 to 1: bytes when there are any, else entries.</summary>
    [ObservableProperty]
    public partial double ProgressFraction { get; private set; }

    [ObservableProperty]
    public partial bool IsScanning { get; private set; }

    /// <summary>0 to 1: the one large file being copied, when there is one to follow (see <see cref="ShowsFileBar"/>).</summary>
    [ObservableProperty]
    public partial double FileFraction { get; private set; }

    /// <summary>
    /// Whether the thin bar of the current file shows: one file at a time (docs/adr/0024), of at least
    /// <see cref="FileBarMinimum"/>, and not the whole operation, which the main bar already is.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowsFileBar { get; private set; }

    [ObservableProperty]
    public partial string CurrentPath { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanUndo { get; private set; }

    /// <summary>The window is closing: conflicts are answered Cancel, nothing is reloaded or reported.</summary>
    public bool IsClosing { get; private set; }

    /// <summary>Completes when every command started so far has ended: operation, reloads and report. For tests.</summary>
    public Task Settled => _settled;

    public Task CopyAsync(PanelViewModel from, PanelViewModel to) => Track(TransferAsync(TransferKind.Copy, from, to));

    public Task MoveAsync(PanelViewModel from, PanelViewModel to) => Track(TransferAsync(TransferKind.Move, from, to));

    public Task NewFolderAsync(PanelViewModel panel, PanelViewModel other) => Track(NewFolderCoreAsync(panel, other));

    /// <summary>Shift+F6: a new name for the entry under the cursor, in its folder (docs/adr/0053).</summary>
    public Task RenameAsync(PanelViewModel panel, PanelViewModel other) => Track(RenameCoreAsync(panel, other));

    public Task DeleteAsync(PanelViewModel panel, PanelViewModel other, bool permanent) => Track(DeleteCoreAsync(panel, other, permanent));

    public Task UndoAsync(PanelViewModel panel, PanelViewModel other) => Track(UndoCoreAsync(panel, other));

    /// <summary>Alt+F5: packs the selection into an archive, by default in the other panel's folder (docs/adr/0042).</summary>
    public Task PackAsync(PanelViewModel from, PanelViewModel to) => Track(PackCoreAsync(from, to));

    /// <summary>Alt+F9: unpacks the selected archives, by default into the other panel's folder.</summary>
    public Task UnpackAsync(PanelViewModel from, PanelViewModel to) => Track(UnpackCoreAsync(from, to));

    /// <summary>Alt+Shift+F9: reads every entry of the selected archives, and says what it found.</summary>
    public Task TestArchivesAsync(PanelViewModel panel) => Track(TestCoreAsync(panel));

    /// <summary>
    /// Compare by content (docs/adr/0062): two files byte for byte, on any file systems; says whether they differ and
    /// from which byte.
    /// </summary>
    public Task CompareContentAsync(PanelViewModel panel, PanelViewModel other) => Track(CompareCoreAsync(panel, other));

    /// <summary>
    /// Shift+F2 (docs/adr/0063): marks, in both panels, the files on one side only, the newer of each pair, and both of
    /// a pair with the same time and another size. Nothing is read or changed; when nothing differs it says so. With
    /// <paramref name="byContent"/> (Alt+Shift+F2, §6) the pairs of the same size are read first, in the queue: one with
    /// the same content is not marked whatever its times. Cancelled, no mark changes.
    /// </summary>
    public Task CompareFoldersAsync(PanelViewModel left, PanelViewModel right, bool byContent = false) =>
        Track(CompareFoldersCoreAsync(left, right, byContent));

    /// <summary>The unpack dialog's check box as last left, for the session.</summary>
    private bool _folderPerArchive = true;

    /// <summary>Cancels what is running and everything waiting.</summary>
    [RelayCommand]
    public void Cancel() => _queue.CancelAll();

    /// <summary>
    /// Before the window closes. Idle: close. Busy: ask; on yes, cancel everything, wait for it to stop (each entry in
    /// hand is cleaned up), then close (docs/adr/0014).
    /// </summary>
    /// <returns>True to close.</returns>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (!_queue.IsBusy)
        {
            return true;
        }

        if (Prompts is { } prompts && !await prompts.ConfirmQuitWhileBusyAsync())
        {
            return false;
        }

        IsClosing = true;
        _queue.CancelAll();
        await _queue.WhenIdle;
        return true;
    }

    internal Task<ConflictAnswer> AskConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken) =>
        IsClosing || Prompts is not { } prompts
            ? Task.FromResult(new ConflictAnswer(ConflictAction.Cancel, ForAll: true))
            : prompts.AskConflictAsync(existing, incoming, cancellationToken);

    /// <summary>
    /// Progress of the running operation, on the UI thread: entries, and where there are bytes, how many of how many,
    /// how fast and how long is left, once the operation's rate can be told (<see cref="TransferRate"/>).
    /// </summary>
    internal void Show(UiObserver observer, in OperationProgress progress)
    {
        ProgressTitle = observer.Title;
        IsScanning = progress.Scanning;
        CurrentPath = string.IsNullOrEmpty(progress.Current.Scheme) ? string.Empty : VfsPaths.Display(progress.Current);   // none yet
        if (progress.Scanning)
        {
            ProgressText = _strings.ProgressScanning;
            ShowsFileBar = false;
            ProgressFraction = 0;
            return;
        }

        string text = _strings.ProgressFiles(progress.FilesTotal, progress.FilesDone.ToString("N0", _strings.Formatting));
        if (progress.BytesTotal > 0)
        {
            observer.Rate.Sample(progress.Elapsed, progress.BytesDone);
            text = _strings.ProgressJoin(text, _strings.ProgressBytes(_format.Size(progress.BytesDone), _format.Size(progress.BytesTotal)));
            if (observer.RateText is null || progress.Elapsed - observer.RateShownAt >= RateRefresh)
            {
                observer.RateText = RateText(observer.Rate, progress);
                observer.RateShownAt = progress.Elapsed;
            }

            if (observer.RateText.Length > 0)
            {
                text = _strings.ProgressJoin(text, observer.RateText);
            }
        }

        ProgressText = text;
        ProgressFraction = progress.BytesTotal > 0 ? (double)progress.BytesDone / progress.BytesTotal
            : progress.FilesTotal > 0 ? (double)progress.FilesDone / progress.FilesTotal
            : 0;
        ShowsFileBar = progress.CurrentTotal >= FileBarMinimum && progress.CurrentTotal < progress.BytesTotal;
        FileFraction = progress.CurrentTotal > 0 ? Math.Min(1, (double)progress.CurrentDone / progress.CurrentTotal) : 0;
    }

    /// <summary>Speed, then time left, as far as each is known; empty before either is.</summary>
    private string RateText(TransferRate rate, in OperationProgress progress)
    {
        string? text = rate.BytesPerSecond is { } perSecond ? _strings.ProgressSpeed(_format.Size((long)perSecond)) : null;
        if (rate.Remaining(progress.BytesDone, progress.BytesTotal) is { } left && left > TimeSpan.Zero)
        {
            text = text is null ? TimeLeft(left) : _strings.ProgressJoin(text, TimeLeft(left));
        }

        return text ?? string.Empty;
    }

    /// <summary>Rounded up, so it never promises less than is left: by 5 seconds, then by minutes.</summary>
    private string TimeLeft(TimeSpan left)
    {
        if (left < TimeSpan.FromMinutes(1))
        {
            return _strings.ProgressLeftSeconds(Math.Max(5, (long)Math.Ceiling(left.TotalSeconds / 5) * 5));
        }

        long minutes = (long)Math.Ceiling(left.TotalMinutes);
        return minutes < 60
            ? _strings.ProgressLeftMinutes(minutes)
            : _strings.ProgressLeftHours(minutes / 60, minutes % 60);
    }

    // The other panel's Place, not its Path: opposite found files (docs/adr/0060) the folder their search started in is
    // offered, since nothing can be put into the list itself. The same in what packing and unpacking offer.
    private Task TransferAsync(TransferKind kind, PanelViewModel from, PanelViewModel to) =>
        TransferCoreAsync(kind, from.Selection(), to.Place, from, from, to);

    /// <summary>
    /// Copies or moves <paramref name="sources"/> dropped on a panel (docs/adr/0058): the same question as F5/F6, with
    /// <paramref name="target"/> filled in, so a slip of the mouse costs one Esc. <paramref name="from"/> is the panel
    /// they were dragged from, if any (Finder's are not): its marks go once done.
    /// </summary>
    public Task DropAsync(TransferKind kind, IReadOnlyList<VfsPath> sources, VfsPath target, PanelViewModel? from, PanelViewModel to, PanelViewModel other)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return sources.Count == 0 || !VfsPaths.TryGetParent(sources[0], out _, out _)
            ? Task.CompletedTask
            : Track(TransferCoreAsync(kind, sources, target, from, to, other));
    }

    /// <summary>Whether something can be copied or moved into <paramref name="folder"/>: not inside an archive (docs/adr/0017).</summary>
    public bool CanWriteTo(VfsPath folder) => IsWritable(folder);

    private async Task TransferCoreAsync(
        TransferKind kind, IReadOnlyList<VfsPath> sources, VfsPath suggested, PanelViewModel? marked, PanelViewModel panel, PanelViewModel other)
    {
        if (sources.Count == 0 || Prompts is not { } prompts)
        {
            return;
        }

        // A move ends by removing the sources: refused where nothing can be removed, before asking anything.
        // Asked of the entries, not of the panel: found files (docs/adr/0060) are listed away from where they live.
        if (kind == TransferKind.Move && !IsWritable(sources[0]))
        {
            await prompts.ShowReportAsync([_strings.RefuseReadOnlyMove]);
            return;
        }

        string? problem = null;
        VfsPath target;
        while (true)
        {
            string? typed = await prompts.AskTargetAsync(kind, sources.Count, VfsPaths.Display(suggested), problem);
            if (typed is null)
            {
                return;
            }

            (target, problem) = await CheckTargetAsync(suggested, typed.Trim());
            if (problem is null)
            {
                break;
            }
        }

        OperationRequest request = kind == TransferKind.Copy ? new CopyRequest(sources, target) : new MoveRequest(sources, target);
        string title = kind == TransferKind.Copy ? _strings.ProgressCopy : _strings.ProgressMove;
        // Each source is unmarked as soon as it is done; what failed, was skipped or was left by a cancel stays marked,
        // ready to try again, as in Total Commander.
        OperationReport? report = await RunAsync(request, title, marked);
        if (report is null)
        {
            return;
        }

        await FinishAsync(panel, other, _report.Lines(report));
    }

    private async Task PackCoreAsync(PanelViewModel from, PanelViewModel to)
    {
        IReadOnlyList<VfsPath> sources = from.Selection();
        if (sources.Count == 0 || Prompts is not { } prompts)
        {
            return;
        }

        IReadOnlyList<RegisteredPacker> packers = _catalog.Packers;
        if (packers.Count == 0)
        {
            await prompts.ShowReportAsync([_strings.RefuseNoPackers]);
            return;
        }

        var formats = new PackFormat[packers.Count];
        for (int i = 0; i < formats.Length; i++)
        {
            formats[i] = new PackFormat(packers[i].Packer.FormatName, packers[i].Packer.Suffix);
        }

        string suggestion = VfsPaths.Display(VfsPaths.Child(to.Place, ArchiveName(from, sources) + formats[0].Suffix));
        string? problem = null;
        VfsPath archive;
        while (true)
        {
            string? typed = await prompts.AskPackAsync(sources.Count, suggestion, formats, FormatOf(formats, suggestion), problem);
            if (typed is null)
            {
                return;
            }

            suggestion = typed;
            (archive, problem) = await CheckArchiveAsync(to.Place, typed.Trim());
            if (problem is null)
            {
                break;
            }
        }

        OperationReport? report = await RunAsync(new PackRequest(sources, archive, ExcludeFromPacks()), _strings.ProgressPack);
        if (report is null)
        {
            return;
        }

        from.ClearMarks();
        await FinishAsync(from, to, _report.Lines(report));
    }

    private async Task UnpackCoreAsync(PanelViewModel from, PanelViewModel to)
    {
        List<VfsPath> archives = Archives(from.Selection());
        if (Prompts is not { } prompts || from.Selection().Count == 0)
        {
            return;
        }

        if (archives.Count == 0)
        {
            await prompts.ShowReportAsync([_strings.RefuseNoArchives]);
            return;
        }

        string? problem = null;
        string suggestion = VfsPaths.Display(to.Place);
        VfsPath target;
        while (true)
        {
            UnpackChoice? choice = await prompts.AskUnpackAsync(archives.Count, suggestion, _folderPerArchive, problem);
            if (choice is not { } chosen)
            {
                return;
            }

            _folderPerArchive = chosen.FolderPerArchive;
            suggestion = chosen.Target;
            (target, problem) = await CheckTargetAsync(to.Place, chosen.Target.Trim());
            if (problem is null)
            {
                break;
            }
        }

        OperationReport? report = await RunAsync(new UnpackRequest(archives, target, _folderPerArchive), _strings.ProgressUnpack);
        if (report is null)
        {
            return;
        }

        from.ClearMarks();
        await FinishAsync(from, to, _report.Lines(report));
    }

    private async Task TestCoreAsync(PanelViewModel panel)
    {
        List<VfsPath> archives = Archives(panel.Selection());
        if (Prompts is not { } prompts || panel.Selection().Count == 0)
        {
            return;
        }

        if (archives.Count == 0)
        {
            await prompts.ShowReportAsync([_strings.RefuseNoArchives]);
            return;
        }

        OperationReport? report = await RunAsync(new TestRequest(archives), _strings.ProgressTest);
        if (report is null)
        {
            return;
        }

        List<string> lines = _report.Lines(report);
        if (lines.Count == 0 && report.End != OperationEnd.Completed)
        {
            return;   // cancelled before anything failed: nothing was found, and nothing was shown to be sound
        }

        if (lines.Count == 0)
        {
            lines.Add(_strings.ReportTestClean(report.Done));
            if (archives.Exists(IsPlainTar))
            {
                lines.Add(_strings.ReportTestUnchecked);
            }
        }

        if (!IsClosing)
        {
            await prompts.ShowTestResultAsync(lines);
        }
    }

    private async Task CompareFoldersCoreAsync(PanelViewModel left, PanelViewModel right, bool byContent)
    {
        if (Prompts is not { } prompts)
        {
            return;
        }

        if (!left.IsFound && !right.IsFound && left.Place == right.Place)
        {
            await prompts.ShowReportAsync([_strings.RefuseCompareFoldersSame]);
            return;
        }

        if (PanelViewModel.PlanFolders(left, right, byContent) is not { } plan)
        {
            await prompts.ShowReportAsync([_strings.RefuseCompareFoldersWhole]);
            return;
        }

        List<string> failures = [];
        if (plan.Pairs.Count > 0)
        {
            OperationReport? report = await RunAsync(new CompareFoldersRequest(plan.Pairs, plan.Bytes), _strings.ProgressCompareFolders);
            if (report is null || IsClosing)
            {
                return;
            }

            failures = _report.Lines(report);
            if (report.Comparisons is not { } answers)
            {
                if (failures.Count > 0)
                {
                    await prompts.ShowReportAsync(failures);
                }

                return;   // stopped: the marks stay as they were
            }

            for (int i = 0; i < answers.Length; i++)
            {
                switch (answers[i])
                {
                    case SameContent:
                        plan.Settle(i, differs: false);
                        break;
                    case DifferentSize or DifferentContent:
                        plan.Settle(i, differs: true);
                        break;
                    case ComparisonFailed or ComparisonCancelled:
                        break;   // reported among the failures; not marked, since nothing is known about it
                }
            }
        }

        // A panel that went elsewhere while the pairs were read keeps its marks: these names are of another folder.
        if (left.Place == plan.LeftPlace)
        {
            left.MarkOnly(plan.Left);
        }

        if (right.Place == plan.RightPlace)
        {
            right.MarkOnly(plan.Right);
        }

        if (failures.Count > 0)
        {
            await prompts.ShowReportAsync(failures);
        }
        else if (!plan.Differs)
        {
            await prompts.ShowReportAsync([_strings.ReportCompareFoldersSame(plan.Same)]);
        }
    }

    private async Task CompareCoreAsync(PanelViewModel panel, PanelViewModel other)
    {
        if (Prompts is not { } prompts)
        {
            return;
        }

        if (ComparedFiles(panel, other) is not { } pair)
        {
            await prompts.ShowReportAsync([_strings.RefuseComparePick]);
            return;
        }

        OperationReport? report = await RunAsync(new CompareRequest(pair.Left, pair.Right), _strings.ProgressCompare);
        if (report is null || IsClosing)
        {
            return;
        }

        List<string> failures = _report.Lines(report);
        if (report.Comparison is not { } comparison)
        {
            if (failures.Count > 0)
            {
                await prompts.ShowReportAsync(failures);
            }

            return;   // stopped before it knew: nothing to say
        }

        bool differs = comparison switch
        {
            DifferentSize or DifferentContent => true,
            SameContent or ComparisonFailed or ComparisonCancelled => false,
        };
        if (differs && OpenDiff is { } openDiff && await openDiff(pair.Left, pair.Right))
        {
            return;   // the lines show where they differ: more than the first byte that does
        }

        string verdict = comparison switch
        {
            SameContent same => _strings.ReportCompareSame(same.Length),
            DifferentSize size => _strings.ReportCompareSize(_strings.SizeBytes(size.LeftLength), _strings.SizeBytes(size.RightLength)),
            DifferentContent content => _strings.ReportCompareContent(
                content.Offset.ToString("N0", _strings.Formatting),
                content.Offset.ToString("X", CultureInfo.InvariantCulture)),
            ComparisonFailed or ComparisonCancelled => string.Empty,   // never kept as an answer: the walker reports them
        };
        await prompts.ShowCompareResultAsync([VfsPaths.Display(pair.Left), VfsPaths.Display(pair.Right), verdict]);
    }

    /// <summary>
    /// Which two files to compare, as Total Commander picks them: two marked in the active panel; or the active panel's
    /// one file (marked, or else under the cursor) against the other panel's one marked file, or else its file of the
    /// same name, or else its file under the cursor. Null when that does not make two.
    /// </summary>
    private static (VfsPath Left, VfsPath Right)? ComparedFiles(PanelViewModel panel, PanelViewModel other)
    {
        // The marked entries the view still shows, counted from the list: a filter may hide some of the marks.
        IReadOnlyList<VfsPath> marked = panel.MarkedCount > 0 ? panel.Selection() : [];
        if (marked.Count == 2)
        {
            return (marked[0], marked[1]);
        }

        VfsPath? first = panel.MarkedCount == 0 ? panel.CursorFile() : marked.Count == 1 ? marked[0] : null;
        if (first is not { } left)
        {
            return null;
        }

        IReadOnlyList<VfsPath> otherMarked = other.MarkedCount > 0 ? other.Selection() : [];
        if (otherMarked.Count > 1 || (other.MarkedCount > 0 && otherMarked.Count == 0))
        {
            return null;
        }

        VfsPath? second = otherMarked.Count == 1 ? otherMarked[0] : Namesake(left, other) ?? other.CursorFile();
        return second is { } right && right != left ? (left, right) : null;
    }

    /// <summary>The file of the same name in the other panel's folder; none when that is the file itself (both panels in one folder).</summary>
    private static VfsPath? Namesake(VfsPath file, PanelViewModel other)
    {
        if (!VfsPaths.TryGetParent(file, out _, out string? name) || name is null || other.Rows.IndexOfName(name) < 0)
        {
            return null;
        }

        VfsPath namesake = other.EntryPath(name);
        return namesake == file ? null : namesake;
    }

    /// <summary>The format whose suffix <paramref name="name"/> ends in, the longest; the first when none.</summary>
    private static int FormatOf(PackFormat[] formats, string name)
    {
        int found = 0;
        int longest = 0;
        for (int i = 0; i < formats.Length; i++)
        {
            string suffix = formats[i].Suffix;
            if (suffix.Length > longest && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                found = i;
                longest = suffix.Length;
            }
        }

        return found;
    }

    /// <summary>The selected entries that open as archives; the rest are not archives to unpack or test.</summary>
    private List<VfsPath> Archives(IReadOnlyList<VfsPath> selection)
    {
        List<VfsPath> archives = [];
        foreach (VfsPath path in selection)
        {
            if (VfsPaths.TryGetParent(path, out _, out string? name) && name is not null && _catalog.TryGetArchiveScheme(name, out _))
            {
                archives.Add(path);
            }
        }

        return archives;
    }

    /// <summary>A tar without compression keeps no checksum of its content: the test says it checked only the structure.</summary>
    private bool IsPlainTar(VfsPath archive) =>
        VfsPaths.TryGetParent(archive, out _, out string? name) && name is not null
        && _catalog.TryGetArchiveScheme(name, out string? scheme) && scheme == "tar";

    /// <summary>
    /// What a packed archive is called by default: what is packed when it is one entry (a file without its extension),
    /// else the folder it is packed from.
    /// </summary>
    private static string ArchiveName(PanelViewModel from, IReadOnlyList<VfsPath> sources)
    {
        VfsPath named = sources.Count == 1 ? sources[0] : from.Place;
        if (!VfsPaths.TryGetParent(named, out _, out string? name) || string.IsNullOrEmpty(name))
        {
            VfsPaths.TryGetParent(sources[0], out _, out name);
            named = sources[0];
        }

        name ??= string.Empty;   // never: a selected entry always has a name
        int dot = FileNameExtension.Start(name);
        bool isFile = sources.Count == 1 && from.CursorFile() == named;
        return isFile && dot > 0 ? name[..dot] : name;
    }

    /// <summary>
    /// What a typed archive path means, and why it cannot be one: a refused address, a name no packer writes, a folder
    /// that does not exist or cannot be written. Null problem: pack there.
    /// </summary>
    private async Task<(VfsPath Archive, string? Problem)> CheckArchiveAsync(VfsPath folder, string typed) =>
        VfsPaths.FromTyped(folder, typed, Addresses) switch
        {
            TypedPath path => (path.Path, await ArchiveProblemAsync(path.Path, typed)),
            AddressRejected rejected => (folder, AddressProblemText.For(_strings, rejected.Problem, typed)),
        };

    /// <summary>Why an archive cannot be written at <paramref name="path"/>; null when it can.</summary>
    private async Task<string?> ArchiveProblemAsync(VfsPath path, string typed)
    {
        if (!IsAbsolute(path) || !VfsPaths.TryGetParent(path, out VfsPath parent, out string? name) || name is null
            || !_catalog.TryGetFileSystem(parent.Scheme, out IFileSystemProvider? provider))
        {
            return _strings.DialogPackNoFolder(typed);
        }

        if (!_catalog.TryGetPacker(name, out _))
        {
            return _strings.DialogPackUnknownFormat(typed);
        }

        StatResult stat = await Task.Run(() => StatTargetAsync(provider, parent));
        return stat switch
        {
            Found { Entry.Kind: FileEntryKind.Directory } =>
                provider is IWritableFileSystemProvider ? null : _strings.DialogPackReadOnly(typed),
            Unavailable unavailable => UnavailableText.For(_strings, unavailable.Reason),
            Found or NotFound or Denied or Unreadable or Failed or Cancelled => _strings.DialogPackNoFolder(typed),
        };
    }

    private async Task DeleteCoreAsync(PanelViewModel panel, PanelViewModel other, bool permanent)
    {
        IReadOnlyList<VfsPath> items = panel.Selection();
        if (items.Count == 0 || Prompts is not { } prompts)
        {
            return;
        }

        if (!IsWritable(items[0]))   // the entries' own file system: found files live elsewhere (docs/adr/0060)
        {
            await prompts.ShowReportAsync([_strings.RefuseReadOnlyHere]);
            return;
        }

        if (!await prompts.ConfirmDeleteAsync(permanent ? DeleteKind.Permanent : DeleteKind.Trash, items.Count))
        {
            return;
        }

        OperationReport? report = await RunAsync(new DeleteRequest(items, permanent), permanent ? _strings.ProgressDelete : _strings.ProgressTrash);
        if (report is null)
        {
            return;
        }

        // Entries whose location has no trash were left alone: offer permanent deletion for those alone, with the
        // same strong confirmation as Shift+F8. Declined, they stay in the report.
        List<VfsPath> noTrash = report.Failed.FindAll(f => f.Error.Value is TrashUnavailable).ConvertAll(f => f.Path);
        if (noTrash.Count > 0 && report.End == OperationEnd.Completed && await prompts.ConfirmDeleteAsync(DeleteKind.NoTrash, noTrash.Count))
        {
            OperationReport? second = await RunAsync(new DeleteRequest(noTrash, Permanent: true), _strings.ProgressDelete);
            if (second is null)
            {
                return;
            }

            report = Merged(report, second);
        }

        panel.ClearMarks();
        await FinishAsync(panel, other, _report.Lines(report));
    }

    private async Task NewFolderCoreAsync(PanelViewModel panel, PanelViewModel other)
    {
        if (Prompts is not { } prompts)
        {
            return;
        }

        if (!IsWritable(panel.Path))
        {
            await prompts.ShowReportAsync([_strings.RefuseReadOnlyHere]);
            return;
        }

        if (await prompts.AskFolderNameAsync() is not { } typed)
        {
            return;
        }

        string name = typed.Trim();
        if (name.Length == 0)
        {
            return;
        }

        if (!IsValidName(name, panel.Path))
        {
            await prompts.ShowReportAsync([_strings.ReportLine(name, _strings.ErrorInvalidName)]);
            return;
        }

        OperationReport? report = await RunAsync(new CreateDirectoryRequest(VfsPaths.Child(panel.Path, name)), _strings.ProgressNewFolder);
        if (report is null)
        {
            return;
        }

        await FinishAsync(panel, other, _report.Lines(report), focus: name);
    }

    /// <summary>
    /// Asks until the name is valid or the user gives up. The answer is taken as typed, never trimmed: a prefilled
    /// name with a space added is a different name, and a change of case alone is a rename. Marks are left alone.
    /// </summary>
    private async Task RenameCoreAsync(PanelViewModel panel, PanelViewModel other)
    {
        if (Prompts is not { } prompts || panel.CursorRow() is not { } row)
        {
            return;
        }

        if (!IsWritable(panel.Path))
        {
            await prompts.ShowReportAsync([_strings.RefuseReadOnlyHere]);
            return;
        }

        string current = row.Name;
        string? problem = null;
        string name;
        while (true)
        {
            if (await prompts.AskNewNameAsync(current, EntryNames.StemLength(current, row.IsDirectory), problem) is not { } typed)
            {
                return;
            }

            name = typed;
            if (string.Equals(name, current, StringComparison.Ordinal))
            {
                return;   // Enter on the name as it was: nothing to do
            }

            if (IsValidName(name, panel.Path))
            {
                break;
            }

            problem = _strings.ErrorInvalidName;
        }

        VfsPath source = VfsPaths.Child(panel.Path, current);
        VfsPath target = VfsPaths.Child(panel.Path, name);
        OperationReport? report = await RunAsync(new RenameRequest(source, target), _strings.ProgressRename);
        if (report is null)
        {
            return;
        }

        // The cursor follows the entry, unless it was moved while the rename waited its turn.
        bool renamed = report.Done > 0;
        string? focus = renamed && panel.CursorRow()?.Name == current ? name : null;

        // The other panel may be inside what was renamed (a folder, or an archive opened as one): it follows.
        if (renamed && VfsPaths.Rebase(other.Path, source, target) is { } moved && moved != other.Path)
        {
            await Task.WhenAll(panel.ReloadAsync(focus), other.LoadAsync(moved));
            await ReportAsync(_report.Lines(report));
            return;
        }

        await FinishAsync(panel, other, _report.Lines(report), focus);
    }

    private async Task UndoCoreAsync(PanelViewModel panel, PanelViewModel other)
    {
        var observer = new UiObserver(this, _strings.ProgressUndo);
        QueuedOperation? operation = _queue.UndoLast(observer);
        if (operation is null)
        {
            return;
        }

        OperationReport? report = await AwaitAsync(operation, observer);
        if (report is not null)
        {
            await FinishAsync(panel, other, _report.Lines(report));
        }
    }

    /// <summary>
    /// One report for F8 and the permanent deletion that followed it: the trash failures the second one handled are
    /// replaced by its own outcome, so the user reads a single list.
    /// </summary>
    private static OperationReport Merged(OperationReport trash, OperationReport permanent)
    {
        var merged = new OperationReport { End = permanent.End, Done = trash.Done + permanent.Done };
        merged.Failed.AddRange(trash.Failed.FindAll(f => f.Error.Value is not TrashUnavailable));
        merged.Failed.AddRange(permanent.Failed);
        merged.Skipped.AddRange(trash.Skipped);
        merged.Skipped.AddRange(permanent.Skipped);
        return merged;
    }

    /// <returns>The report, or null when the window is closing (nothing more to show).</returns>
    // marked: the panel whose marks the sources are, to unmark each one as it is done.
    private Task<OperationReport?> RunAsync(OperationRequest request, string title, PanelViewModel? marked = null)
    {
        var observer = new UiObserver(this, title, marked is null ? null : marked.Unmark);
        return AwaitAsync(_queue.Enqueue(request, observer), observer);
    }

    private async Task<OperationReport?> AwaitAsync(QueuedOperation operation, UiObserver observer)
    {
        _running++;
        IsBusy = true;
        ProgressTitle = observer.Title;
        OperationReport report;
        try
        {
            report = await operation.Completion;
        }
        finally
        {
            observer.Drain();
            observer.Ended = true;
            _running--;
            IsBusy = _running > 0;
            if (!IsBusy)
            {
                ProgressTitle = ProgressText = CurrentPath = string.Empty;
                ProgressFraction = FileFraction = 0;
                IsScanning = ShowsFileBar = false;
            }

            CanUndo = _queue.CanUndo;
        }

        return IsClosing ? null : report;
    }

    /// <summary>Each panel lists its own folder again; then the report, if anything went wrong.</summary>
    private async Task FinishAsync(PanelViewModel panel, PanelViewModel other, List<string> lines, string? focus = null)
    {
        await Task.WhenAll(panel.ReloadAsync(focus), other.ReloadAsync());
        await ReportAsync(lines);
    }

    private async Task ReportAsync(List<string> lines)
    {
        if (lines.Count > 0 && Prompts is { } prompts && !IsClosing)
        {
            await prompts.ShowReportAsync(lines);
        }
    }

    /// <summary>
    /// What a typed target means, and why it cannot be one: a refused address, a place out of reach, not an existing
    /// folder, or read-only. Null problem: copy there.
    /// </summary>
    private async Task<(VfsPath Target, string? Problem)> CheckTargetAsync(VfsPath folder, string typed) =>
        VfsPaths.FromTyped(folder, typed, Addresses) switch
        {
            TypedPath path => (path.Path, await TargetProblemAsync(path.Path, typed)),
            AddressRejected rejected => (folder, AddressProblemText.For(_strings, rejected.Problem, typed)),
        };

    /// <summary>
    /// The typed target must be an absolute path to an existing folder that can be written. A relative one would
    /// resolve against the process's working directory, a place the user never saw. Checked on the pool: a provider may
    /// stat inline, and a dead mount must not freeze the window.
    /// </summary>
    private async Task<string?> TargetProblemAsync(VfsPath path, string typed)
    {
        if (!IsAbsolute(path) || !_catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider))
        {
            return _strings.DialogTargetNotAFolder(typed);
        }

        StatResult stat = await Task.Run(() => StatTargetAsync(provider, path));
        return stat switch
        {
            Found { Entry.Kind: FileEntryKind.Directory } =>
                provider is IWritableFileSystemProvider ? null : _strings.DialogTargetReadOnly(typed),
            Unavailable unavailable => UnavailableText.For(_strings, unavailable.Reason),
            Found or NotFound or Denied or Unreadable or Failed or Cancelled => _strings.DialogTargetNotAFolder(typed),
        };
    }

    /// <summary>Whether the provider of <paramref name="path"/> can write at all: an archive cannot (docs/adr/0017).</summary>
    private bool IsWritable(VfsPath path) =>
        _catalog.TryGetFileSystem(path.Scheme, out IFileSystemProvider? provider) && provider is IWritableFileSystemProvider;

    /// <summary>What fills in a typed server address: this account's name and each remote scheme's port.</summary>
    private AddressDefaults Addresses => new(Environment.UserName, _catalog);

    private static bool IsAbsolute(VfsPath path) =>
        path.Scheme == VfsPath.LocalScheme ? Path.IsPathFullyQualified(path.Path) : path.Path.StartsWith('/', StringComparison.Ordinal);

    private static async Task<StatResult> StatTargetAsync(IFileSystemProvider provider, VfsPath path)
    {
        // A link to a folder is a valid target: follow it where the provider can.
        VfsPath real = provider is IWritableFileSystemProvider writable
            && await writable.ResolveAsync(path, CancellationToken.None) is { Value: Resolved resolved }
            ? resolved.Path
            : path;
        return await provider.StatAsync(real, CancellationToken.None);
    }

    /// <summary>One name, not a path; on a Windows disk, also by Windows' rules (docs/adr/0053). The OS rejects the rest itself.</summary>
    private static bool IsValidName(string name, VfsPath folder) =>
        EntryNames.IsValid(name, windows: OperatingSystem.IsWindows() && folder.Scheme == VfsPath.LocalScheme);

    private Task Track(Task work)
    {
        _settled = _settled.IsCompleted ? work : Task.WhenAll(_settled, work);
        return work;
    }
}
