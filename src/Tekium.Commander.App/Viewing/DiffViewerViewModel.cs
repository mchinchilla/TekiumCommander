using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Diffing;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// Two text files side by side, their differences marked (docs/adr/0064). Read-only. Each side is a
/// <see cref="TextViewerViewModel"/>, which reads, keeps and lets go of its lines as the text viewer does; this adds
/// the comparison: every line of each file read once, on the pool, and turned into a number (<see cref="LineIds"/>),
/// then <see cref="LineDiff"/>, then the rows (<see cref="DiffRows"/>). The texts of the lines are never all held.
/// Every await resumes on the UI thread, so the state needs no lock.
/// </summary>
internal sealed partial class DiffViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    /// <summary>Lines read at a time while comparing.</summary>
    internal const int ReadBatch = 4096;

    /// <summary>A line is compared on this many characters at most; one longer is equal to no other (<see cref="LineIds"/>).</summary>
    internal const int CompareChars = 65_536;

    /// <summary>More lines than this on a side, and it is not compared: a number per line, and the search, must fit.</summary>
    internal const int MaxLines = 5_000_000;

    private readonly RowFormat _format;
    private readonly Action<DiffViewerViewModel> _closed;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ITextDocument? _leftDocument;
    private ITextDocument? _rightDocument;
    private Task? _comparing;
    private Task? _closing;

    /// <param name="left">The left file's lines; this viewer disposes it.</param>
    /// <param name="right">The right file's lines; this viewer disposes it.</param>
    /// <param name="leftName">The left file's name.</param>
    /// <param name="leftLocation">Where the left file is, as the address bar shows it.</param>
    /// <param name="rightName">The right file's name.</param>
    /// <param name="rightLocation">Where the right file is.</param>
    /// <param name="moduleIds">The modules whose objects either side holds.</param>
    /// <param name="format">Sizes, and the strings.</param>
    /// <param name="closed">Called once it has let go of everything.</param>
    public DiffViewerViewModel(
        ITextDocument left,
        ITextDocument right,
        string leftName,
        string leftLocation,
        string rightName,
        string rightLocation,
        IReadOnlyList<string> moduleIds,
        RowFormat format,
        Action<DiffViewerViewModel> closed)
    {
        _format = format;
        _closed = closed;
        _leftDocument = left;
        _rightDocument = right;
        ModuleIds = moduleIds;
        Left = new TextViewerViewModel(left, leftName, leftLocation, moduleIds, format, static _ => { });
        Right = new TextViewerViewModel(right, rightName, rightLocation, moduleIds, format, static _ => { });
        ActiveSide = Left;
        Left.PropertyChanged += OnSideChanged;
        Right.PropertyChanged += OnSideChanged;
        Title = format.Strings.DiffTitle(leftName, rightName);
        StatusText = format.Strings.DiffStatusComparing;
    }

    /// <summary>The viewer asks its window to close (a plugin it holds objects of is being unloaded).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Asks the view to bring a row into view: the first difference once compared, or the next one.</summary>
    public event EventHandler<int>? RowRequested;

    public Strings Strings => _format.Strings;

    /// <summary>Both names: the window's title.</summary>
    public string Title { get; }

    /// <summary>The left file: its lines as shown, its name, place and encoding.</summary>
    public TextViewerViewModel Left { get; }

    /// <summary>The right file.</summary>
    public TextViewerViewModel Right { get; }

    /// <summary>The modules whose objects this viewer holds: the viewers', and the providers' on the way to either file.</summary>
    public IReadOnlyList<string> ModuleIds { get; }

    /// <summary>The rows to show; null while comparing, or when it could not be done.</summary>
    [ObservableProperty]
    public partial DiffRows? Rows { get; private set; }

    [ObservableProperty]
    public partial bool IsComparing { get; private set; } = true;

    /// <summary>How many differences, or that it is still comparing.</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; }

    /// <summary>Why the comparison could not be done, or why its answer is only approximate; null when all is well.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>The longer of the two sides' longest lines: how far the view scrolls sideways.</summary>
    public int MaxLineLength => Math.Max(Left.MaxLineLength, Right.MaxLineLength);

    /// <summary>That a copy is running, or why nothing was copied; null otherwise.</summary>
    [ObservableProperty]
    public partial string? CopyNotice { get; private set; }

    /// <summary>The side last clicked: what "Select all" selects (docs/adr/0068). The left one until then.</summary>
    public TextViewerViewModel ActiveSide { get; set; }

    /// <summary>The side with something selected; null when neither has. Never both: selecting on one clears the other.</summary>
    public TextViewerViewModel? SelectedSide =>
        Left.Selection is { IsEmpty: false } ? Left : Right.Selection is { IsEmpty: false } ? Right : null;

    /// <summary>
    /// The row the eye is on, as the view says: a third of the way down, where a difference asked for is placed. Next
    /// and previous count from it, so the difference shown is never asked for again.
    /// </summary>
    public int ViewFocus { get; set; }

    /// <summary>Done once both documents are disposed.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>Starts comparing in the background.</summary>
    public void Start() => _comparing = CompareAsync();

    public bool DependsOn(string moduleId)
    {
        foreach (string id in ModuleIds)
        {
            if (id == moduleId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Brings the next difference after <see cref="ViewFocus"/> into view; false when there is none.</summary>
    public bool NextChange() => Request(Rows?.NextChange(ViewFocus) ?? -1);

    /// <summary>Brings the difference before <see cref="ViewFocus"/> into view; false when there is none.</summary>
    public bool PreviousChange() => Request(Rows?.PreviousChange(ViewFocus) ?? -1);

    /// <summary>Selects the whole file of <see cref="ActiveSide"/>.</summary>
    public void SelectAll() => ActiveSide.SelectAll();

    /// <summary>
    /// The text selected, as its file has it; null when there is nothing to put on the clipboard. A copy of the other
    /// side still running stops: ending later, it would replace this one.
    /// </summary>
    public Task<string?> CopyAsync()
    {
        if (SelectedSide is not { } side)
        {
            return Task.FromResult<string?>(null);
        }

        (side == Left ? Right : Left).StopCopying();
        return side.CopyAsync();
    }

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Stops comparing, waits for it, and disposes both documents. Idempotent.</summary>
    public Task CloseAsync() => _closing ??= CloseCoreAsync();

    /// <summary>The same as <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    /// <summary>
    /// A side could not read lines it shows again (a connection dropped): said in the banner, or its rows would be
    /// left empty with nothing said. The first problem stays. What is selected on one side takes it from the other.
    /// </summary>
    private void OnSideChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TextViewerViewModel.Problem) && sender is TextViewerViewModel { Problem: { } problem })
        {
            Problem ??= problem;
        }
        else if (e.PropertyName == nameof(TextViewerViewModel.CopyNotice))
        {
            CopyNotice = Left.CopyNotice ?? Right.CopyNotice;
        }
        else if (e.PropertyName == nameof(TextViewerViewModel.Selection) && sender is TextViewerViewModel { Selection: not null } side)
        {
            ActiveSide = side;
            (side == Left ? Right : Left).ClearSelection();
        }
    }

    private bool Request(int row)
    {
        if (row < 0)
        {
            return false;
        }

        RowRequested?.Invoke(this, row);
        return true;
    }

    private async Task CloseCoreAsync()
    {
        await _stop.CancelAsync();
        if (_comparing is { } comparing)
        {
            await comparing;
        }

        // Each side disposes its document: they were handed over with the side.
        await Left.CloseAsync();
        await Right.CloseAsync();
        _leftDocument = null;
        _rightDocument = null;
        _stop.Dispose();
        _closed(this);
        _closedSource.SetResult();
    }

    private async Task CompareAsync()
    {
        CancellationToken token = _stop.Token;
        ITextDocument left = _leftDocument!;
        ITextDocument right = _rightDocument!;
        var ids = new LineIds();

        // One side after the other: a server or an archive serves one call at a time, and LineIds is not shared safely.
        LinesNumbered leftLines = await Task.Run(() => NumberAsync(left, ids, token)).ConfigureAwait(true);
        if (!Usable(leftLines, Left.Name))
        {
            return;
        }

        LinesNumbered rightLines = await Task.Run(() => NumberAsync(right, ids, token)).ConfigureAwait(true);
        if (!Usable(rightLines, Right.Name))
        {
            return;
        }

        int[] a = leftLines.Ids!;
        int[] b = rightLines.Ids!;
        LineDiffResult result = await Task.Run(() => LineDiff.Compute(a, b)).ConfigureAwait(true);
        if (token.IsCancellationRequested)
        {
            return;
        }

        var rows = new DiffRows(result.Hunks, a.Length, b.Length);
        Rows = rows;
        IsComparing = false;
        StatusText = rows.Changes > 0 ? Strings.DiffStatusChanges(rows.Changes) : Strings.DiffStatusOnlyBreaks;
        if (result.Approximate)
        {
            Problem = Strings.DiffApproximate;
        }

        Request(rows.NextChange(-1));
    }

    /// <summary>False, with the problem said, when a side could not be numbered.</summary>
    private bool Usable(LinesNumbered lines, string name)
    {
        if (lines.Ids is not null)
        {
            return true;
        }

        IsComparing = false;
        StatusText = string.Empty;
        Problem = lines.TooLarge ? Strings.DiffTooLarge(MaxLines, name)
            : lines.Last switch
            {
                Unreadable unreadable => ViewProblemText.Unreadable(Strings, unreadable.Reason),
                Unavailable unavailable => ViewProblemText.Unavailable(Strings, unavailable.Reason),
                Failed failed => Strings.ErrorFailed(failed.NativeErrorCode),
                Cancelled or LinesRead => null,   // closed while comparing: nothing to say
            };
        return false;
    }

    /// <summary>Every line of <paramref name="document"/> as its number, read a batch at a time; the texts are dropped.</summary>
    private static async Task<LinesNumbered> NumberAsync(ITextDocument document, LineIds ids, CancellationToken token)
    {
        var numbers = new List<int>(1024);
        while (true)
        {
            TextReadResult read = await document.ReadLinesAsync(numbers.Count, ReadBatch, CompareChars, token).ConfigureAwait(false);
            if (read.Value is not LinesRead lines)
            {
                return new LinesNumbered(null, read, TooLarge: false);
            }

            foreach (string line in lines.Lines)
            {
                numbers.Add(ids.Of(line, cut: line.Length >= CompareChars));
            }

            if (numbers.Count > MaxLines)
            {
                return new LinesNumbered(null, read, TooLarge: true);
            }

            if (lines.Lines.Count < ReadBatch)
            {
                return new LinesNumbered([.. numbers], read, TooLarge: false);
            }
        }
    }

    /// <summary>A side's lines as numbers; or, when <see cref="Ids"/> is null, why there are none: too many, or the last read's failure.</summary>
    private readonly record struct LinesNumbered(int[]? Ids, TextReadResult Last, bool TooLarge);
}
