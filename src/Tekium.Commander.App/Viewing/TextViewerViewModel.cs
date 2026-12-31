using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Search;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// One text file in a viewer window (docs/adr/0035 §6). Lines come in blocks, decoded once and kept while there is
/// room; the file is indexed in the background so the scroll bar grows while the first screen already shows. Finding
/// text reads the file again, a few lines at a time (docs/adr/0061). Every await resumes on the UI thread, so the
/// state needs no lock.
/// </summary>
internal sealed partial class TextViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    /// <summary>Lines read at a time.</summary>
    internal const int BlockSize = 128;

    /// <summary>Blocks kept decoded: a few screens on each side of the one shown.</summary>
    internal const int MaxBlocks = 64;

    /// <summary>A line longer than this is cut: what fits in any window, and a minified file stays cheap.</summary>
    internal const int MaxChars = 4096;

    /// <summary>Spaces per tab stop.</summary>
    internal const int TabWidth = 4;

    /// <summary>A copy that takes longer than this says it is running: most end before anyone could read it.</summary>
    private static readonly TimeSpan CopyNoticeDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>Lines indexed per step in the background; each step lets reads in.</summary>
    private const int IndexStep = 50_000;

    /// <summary>The plugin's object: dropped once disposed, so a closed viewer never keeps its plugin loaded.</summary>
    private ITextDocument? _document;
    private readonly RowFormat _format;
    private readonly Action<TextViewerViewModel> _closed;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<int, string[]> _blocks = [];
    private readonly Queue<int> _blockOrder = new();
    private readonly HashSet<int> _loading = [];
    private readonly List<Task> _running = [];
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _closing;

    /// <summary>The search that is running; a newer one, or Esc, cancels it.</summary>
    private CancellationTokenSource? _finding;

    /// <summary>The copy that is running; a newer one cancels it.</summary>
    private CancellationTokenSource? _copying;

    public TextViewerViewModel(ITextDocument document, string name, string location, IReadOnlyList<string> moduleIds, RowFormat format, Action<TextViewerViewModel> closed)
    {
        _document = document;
        _format = format;
        _closed = closed;
        Name = name;
        Location = location;
        ModuleIds = moduleIds;
        EncodingName = document.EncodingName;
        SizeText = format.Size(document.Length);
        LinesText = format.Strings.ViewerStatusCounting(0);
        Find = new FindBarViewModel(format.Strings);
        Find.Requested += (_, forward) => _ = FindAsync(forward);
        Find.StopRequested += (_, _) => StopFinding();
        Find.Cleared += (_, _) => Found = null;
    }

    /// <summary>Some lines arrived: the view draws again.</summary>
    public event EventHandler? LinesArrived;

    /// <summary>The viewer asks its window to close (its plugin is being unloaded).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>A search ended on <see cref="Found"/>, even if it is the match already shown: the view goes to it.</summary>
    public event EventHandler? FoundShown;

    /// <summary>What to find in the file, and what the last search said.</summary>
    public FindBarViewModel Find { get; }

    /// <summary>The match shown; null when there is none.</summary>
    [ObservableProperty]
    public partial TextFound? Found { get; private set; }

    /// <summary>What is selected, by columns as shown; null when nothing was (docs/adr/0068).</summary>
    [ObservableProperty]
    public partial TextSelection? Selection { get; private set; }

    /// <summary>What a copy has to say: that it is still reading, or that it copied nothing; null otherwise.</summary>
    [ObservableProperty]
    public partial string? CopyNotice { get; private set; }

    /// <summary>The first line on screen, as the view says: a search starts there once its last match scrolled away.</summary>
    public int ViewTop { get; set; }

    /// <summary>Lines that fit on screen, as the view says.</summary>
    public int ViewLines { get; set; } = 1;

    public Strings Strings => _format.Strings;

    /// <summary>The file's name: the window's title. Data, never translated.</summary>
    public string Name { get; }

    /// <summary>Where the file is, as the address bar shows it.</summary>
    public string Location { get; }

    /// <summary>The modules whose objects this viewer holds: the viewer's, and the providers' on the way to the file.</summary>
    public IReadOnlyList<string> ModuleIds { get; }

    /// <summary>Whether unloading <paramref name="moduleId"/> must close this viewer first (docs/adr/0035 §7).</summary>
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

    /// <summary>An identifier, shown as it is (invariant 11).</summary>
    public string EncodingName { get; }

    public string SizeText { get; }

    /// <summary>Lines known so far; final once <see cref="IsComplete"/>.</summary>
    [ObservableProperty]
    public partial int LineCount { get; private set; }

    [ObservableProperty]
    public partial bool IsComplete { get; private set; }

    /// <summary>The line count as the footer says it: provisional while indexing.</summary>
    [ObservableProperty]
    public partial string LinesText { get; private set; }

    /// <summary>Why the rest of the file cannot be read, once that happens; null while all is well.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>The longest line decoded so far, in characters, tabs expanded: how far the view scrolls sideways.</summary>
    [ObservableProperty]
    public partial int MaxLineLength { get; private set; }

    /// <summary>Done once the document is disposed; pending until then.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>Starts indexing in the background.</summary>
    public void Start() => Track(IndexAsync());

    /// <summary>
    /// Line <paramref name="index"/> if its block is decoded; otherwise null, and the block is requested:
    /// <see cref="LinesArrived"/> follows.
    /// </summary>
    public string? LineAt(int index)
    {
        if (index < 0 || _closing is not null)
        {
            return string.Empty;
        }

        int block = index / BlockSize;
        if (_blocks.TryGetValue(block, out string[]? lines))
        {
            int offset = index - (block * BlockSize);
            return offset < lines.Length ? lines[offset] : string.Empty;
        }

        if (_loading.Add(block))
        {
            Track(LoadAsync(block));
        }

        return null;
    }

    /// <summary>Selects from <paramref name="anchor"/> to <paramref name="caret"/>; the same place twice selects nothing yet.</summary>
    public void Select(TextPosition anchor, TextPosition caret)
    {
        CopyNotice = _copying is null ? null : CopyNotice;
        Selection = new TextSelection(anchor, caret);
    }

    /// <summary>Nothing selected: the other side of a comparison took the selection.</summary>
    public void ClearSelection()
    {
        CopyNotice = _copying is null ? null : CopyNotice;
        Selection = null;
    }

    /// <summary>Moves the selection's end to <paramref name="caret"/>; where it began stays.</summary>
    public void ExtendSelection(TextPosition caret) => Select(Selection?.Anchor ?? caret, caret);

    /// <summary>Selects the word, the blank or the punctuation at a place; nothing while its line is still being read.</summary>
    public void SelectWord(TextPosition at)
    {
        if (LineAt(at.Line) is { } line)
        {
            TextMatch word = TextWords.At(line, at.Column);
            Select(new TextPosition(at.Line, word.Start), new TextPosition(at.Line, word.Start + word.Length));
        }
    }

    /// <summary>Selects a line, without its break. Its end is wherever it ends, past what the viewer shows of it too.</summary>
    public void SelectLine(int line) => Select(new TextPosition(line, 0), new TextPosition(line, int.MaxValue));

    /// <summary>Selects the whole file, the part not indexed yet included.</summary>
    public void SelectAll() => Select(default, TextDocumentCopier.EndOfFile);

    /// <summary>
    /// The text selected, as the file has it: its tabs, and its long lines whole. Null when there is nothing to put on
    /// the clipboard; <see cref="CopyNotice"/> or <see cref="Problem"/> then says why, unless nothing was selected.
    /// Closing the viewer waits for it, as for any other read.
    /// </summary>
    public Task<string?> CopyAsync() => CopyAsync(TextDocumentCopier.MaxChars);

    internal Task<string?> CopyAsync(int maxChars)
    {
        Task<string?> copying = CopyCoreAsync(maxChars);
        Track(copying);
        return copying;
    }

    private async Task<string?> CopyCoreAsync(int maxChars)
    {
        if (_closing is not null || _document is not { } document || Selection is not { IsEmpty: false } selection)
        {
            return null;
        }

        StopCopying();
        var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _copying = stop;
        CancellationToken token = stop.Token;
        CopyNotice = null;
        Task<TextCopyResult> reading = Task.Run(() => ReadSelectionAsync(document, selection, maxChars, token));
        if (await Task.WhenAny(reading, Task.Delay(CopyNoticeDelay, CancellationToken.None)) != reading && _copying == stop && _closing is null)
        {
            CopyNotice = Strings.ViewerCopyRunning;
        }

        TextCopyResult result = await reading;
        bool latest = _copying == stop;
        stop.Dispose();
        if (!latest)
        {
            return null;   // a newer copy took over
        }

        _copying = null;
        CopyNotice = null;
        switch (result)
        {
            case TextCopied copied:
                return copied.Text.Length > 0 ? copied.Text : null;
            case TextTooLong tooLong:
                CopyNotice = Strings.ViewerCopyTooLong(tooLong.MaxChars);
                break;
            case Unreadable unreadable:
                Problem = ViewProblemText.Unreadable(Strings, unreadable.Reason);
                break;
            case Unavailable unavailable:
                Problem = ViewProblemText.Unavailable(Strings, unavailable.Reason);
                break;
            case Failed failed:
                Problem = Strings.ErrorFailed(failed.NativeErrorCode);
                break;
            case Cancelled:
                break;
        }

        return null;
    }

    /// <summary>Stops the copy that is running: it reads in small steps, so it ends at once.</summary>
    public void StopCopying() => _copying?.Cancel();

    /// <summary>
    /// The selection is by columns as shown, and a copy is by the file's characters: both ends are taken back through
    /// the tabs of their own line, read again.
    /// </summary>
    private static async Task<TextCopyResult> ReadSelectionAsync(ITextDocument document, TextSelection selection, int maxChars, CancellationToken cancellationToken)
    {
        var ends = new TextPosition[] { selection.Start, selection.End };
        for (int i = 0; i < ends.Length; i++)
        {
            if (ends[i].Column is 0 or int.MaxValue)
            {
                continue;
            }

            TextReadResult read = await document.ReadLinesAsync(ends[i].Line, 1, MaxChars, cancellationToken).ConfigureAwait(false);
            switch (read)
            {
                case LinesRead lines:
                    ends[i] = ends[i] with { Column = lines.Lines.Count > 0 ? FileColumn(lines.Lines[0], ends[i].Column) : 0 };
                    break;
                case Unreadable unreadable:
                    return unreadable;
                case Unavailable unavailable:
                    return unavailable;
                case Failed failed:
                    return failed;
                case Cancelled cancelled:
                    return cancelled;
            }
        }

        return await TextDocumentCopier.CopyAsync(document, ends[0], ends[1], Environment.NewLine, maxChars, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds the next match, or the previous one, of what <see cref="Find"/> holds: from the match shown while it is on
    /// screen, otherwise from the top of the screen. The file is read on the pool; the view keeps scrolling meanwhile.
    /// Closing the viewer waits for it, as for any other read.
    /// </summary>
    internal Task FindAsync(bool forward)
    {
        Task finding = FindCoreAsync(forward);
        Track(finding);
        return finding;
    }

    private async Task FindCoreAsync(bool forward)
    {
        if (_closing is not null || _document is not { } document || !Find.TryMatcher(out ContentMatcher matcher))
        {
            return;
        }

        StopFinding();
        var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _finding = stop;
        TextPosition from = Found is { } shown && shown.Line >= ViewTop && shown.Line < ViewTop + Math.Max(1, ViewLines)
            ? new TextPosition(shown.Line, forward ? shown.RawStart + shown.RawLength : shown.RawStart)
            : new TextPosition(ViewTop, 0);
        Find.Searching(true);
        CancellationToken token = stop.Token;
        TextFindResult result = await Task.Run(() => TextDocumentFinder.FindAsync(document, matcher, from, forward, token).AsTask());
        bool latest = _finding == stop;
        stop.Dispose();
        if (!latest)
        {
            return;   // a newer search took over: this answer is to a question no longer asked
        }

        _finding = null;
        Find.Searching(false);
        switch (result)
        {
            case TextFindHit hit:
                Show(hit, forward);
                break;
            case TextNotFound nowhere:
                Found = null;
                Find.Say(nowhere.LinesCut ? Strings.ViewerFindNotFoundWithin(TextDocumentFinder.MaxChars) : Strings.ViewerFindNotFound, warning: true);
                break;
            case Unreadable unreadable:
                Find.Say(null);
                Problem = ViewProblemText.Unreadable(Strings, unreadable.Reason);
                break;
            case Unavailable unavailable:
                Find.Say(null);
                Problem = ViewProblemText.Unavailable(Strings, unavailable.Reason);
                break;
            case Failed failed:
                Find.Say(null);
                Problem = Strings.ErrorFailed(failed.NativeErrorCode);
                break;
            case Cancelled:
                Find.Say(null);
                break;
        }
    }

    /// <summary>Stops the search that is running: its lines are read in small steps, so it ends at once.</summary>
    private void StopFinding() => _finding?.Cancel();

    /// <summary>
    /// Makes <paramref name="hit"/> the match shown. The view scrolls only within the lines and the width it knows of,
    /// and the search may be ahead of both the index and the blocks decoded: both are stretched to hold the match.
    /// </summary>
    private void Show(TextFindHit hit, bool forward)
    {
        LineCount = Math.Max(LineCount, hit.Line + 1);
        bool hidden = hit.Start >= MaxChars;
        int start = hidden ? 0 : ShownColumn(hit.Text, hit.Start);
        int end = hidden ? 0 : ShownColumn(hit.Text, Math.Min(hit.Start + hit.Length, MaxChars));
        MaxLineLength = Math.Max(MaxLineLength, end);
        Found = new TextFound(hit.Line, hit.Start, hit.Length, start, end - start);
        if (hidden)
        {
            Find.Say(Strings.ViewerFindHidden(hit.Line + 1), warning: true);
        }
        else
        {
            Find.Say(!hit.Wrapped ? null : forward ? Strings.ViewerFindWrappedStart : Strings.ViewerFindWrappedEnd);
        }

        FoundShown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Asks the window to close; the window then calls <see cref="CloseAsync"/>.</summary>
    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Stops reading, waits for every read in flight, and disposes the document. Idempotent.</summary>
    public Task CloseAsync() => _closing ??= CloseCoreAsync();

    /// <summary>The same as <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    private async Task CloseCoreAsync()
    {
        await _stop.CancelAsync();
        Task[] running;
        lock (_running)
        {
            running = [.. _running];
        }

        await Task.WhenAll(running);
        await _document!.DisposeAsync();
        _document = null;
        _stop.Dispose();
        _finding?.Dispose();   // none is left: every search ended above and let go of its own
        _finding = null;
        _copying?.Dispose();
        _copying = null;
        _blocks.Clear();
        _closed(this);
        _closedSource.SetResult();
    }

    /// <summary>Keeps <paramref name="task"/> until it ends, so closing waits for it. It may end on any thread.</summary>
    private void Track(Task task)
    {
        lock (_running)
        {
            _running.Add(task);
        }

        _ = task.ContinueWith(
            done =>
            {
                lock (_running)
                {
                    _running.Remove(done);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task IndexAsync()
    {
        int wanted = BlockSize;
        while (!_stop.IsCancellationRequested)
        {
            // On the pool: a local read completes at once, and the whole index would otherwise run on the UI thread.
            ITextDocument document = _document!;
            CancellationToken token = _stop.Token;
            TextIndexResult result = await Task.Run(() => document.IndexAsync(wanted, token).AsTask());
            switch (result)
            {
                case TextIndexed indexed:
                    // Never fewer than known: a search may have read past what this step counted (docs/adr/0061).
                    LineCount = Math.Max(LineCount, indexed.LineCount);
                    IsComplete = indexed.IsComplete;
                    LinesText = indexed.IsComplete ? Strings.ViewerStatusLines(LineCount) : Strings.ViewerStatusCounting(LineCount);
                    if (indexed.IsComplete)
                    {
                        return;
                    }

                    wanted = indexed.LineCount + IndexStep;
                    break;
                case Unreadable unreadable:
                    Problem = ViewProblemText.Unreadable(Strings, unreadable.Reason);
                    return;
                case Unavailable unavailable:
                    Problem = ViewProblemText.Unavailable(Strings, unavailable.Reason);
                    return;
                case Failed failed:
                    Problem = Strings.ErrorFailed(failed.NativeErrorCode);
                    return;
                case Cancelled:
                    return;
            }
        }
    }

    private async Task LoadAsync(int block)
    {
        ITextDocument document = _document!;
        CancellationToken token = _stop.Token;
        TextReadResult result = await Task.Run(() => document.ReadLinesAsync(block * BlockSize, BlockSize, MaxChars, token).AsTask());
        _loading.Remove(block);
        switch (result)
        {
            case LinesRead read:
                if (_closing is not null)
                {
                    return;
                }

                string[] lines = new string[read.Lines.Count];
                int longest = MaxLineLength;
                for (int i = 0; i < lines.Length; i++)
                {
                    lines[i] = ExpandTabs(read.Lines[i]);
                    longest = Math.Max(longest, lines[i].Length);
                }

                Keep(block, lines);
                MaxLineLength = longest;
                LinesArrived?.Invoke(this, EventArgs.Empty);
                break;
            case Unreadable unreadable:
                Problem = ViewProblemText.Unreadable(Strings, unreadable.Reason);
                break;
            case Unavailable unavailable:
                Problem = ViewProblemText.Unavailable(Strings, unavailable.Reason);
                break;
            case Failed failed:
                Problem = Strings.ErrorFailed(failed.NativeErrorCode);
                break;
            case Cancelled:
                break;
        }
    }

    private void Keep(int block, string[] lines)
    {
        _blocks[block] = lines;
        _blockOrder.Enqueue(block);
        while (_blocks.Count > MaxBlocks && _blockOrder.TryDequeue(out int oldest))
        {
            _blocks.Remove(oldest);
        }
    }

    /// <summary>The column character <paramref name="index"/> of <paramref name="line"/> shows at, once tabs are expanded.</summary>
    internal static int ShownColumn(string line, int index)
    {
        int column = 0;
        for (int i = 0; i < index && i < line.Length; i++)
        {
            column += line[i] == '\t' ? TabWidth - (column % TabWidth) : 1;
        }

        return column;
    }

    /// <summary>
    /// The character of <paramref name="line"/> that shows at <paramref name="column"/>: the way back from
    /// <see cref="ShownColumn"/>. Within a tab, the nearer side of it. At the end of what is shown, the line's end,
    /// wherever that is: the line may have been cut.
    /// </summary>
    internal static int FileColumn(string line, int column)
    {
        int shown = 0;
        for (int i = 0; i < line.Length; i++)
        {
            int width = line[i] == '\t' ? TabWidth - (shown % TabWidth) : 1;
            if (column < shown + width)
            {
                return (column - shown) * 2 >= width ? i + 1 : i;
            }

            shown += width;
        }

        return int.MaxValue;
    }

    /// <summary>Tabs to spaces at every <see cref="TabWidth"/> columns: the view measures text by character.</summary>
    internal static string ExpandTabs(string line)
    {
        int tab = line.IndexOf('\t', StringComparison.Ordinal);
        if (tab < 0)
        {
            return line;
        }

        var expanded = new System.Text.StringBuilder(line.Length + 16);
        foreach (char c in line)
        {
            if (c == '\t')
            {
                expanded.Append(' ', TabWidth - (expanded.Length % TabWidth));
            }
            else
            {
                expanded.Append(c);
            }
        }

        return expanded.ToString();
    }
}
