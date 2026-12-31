using System.Buffers;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Search;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// A document of pages in a viewer window (docs/adr/0037 §4). The view asks for the pages it shows at the width it
/// shows them; they are drawn by the plugin on the pool, one at a time, and a few are kept. The plugin's document is
/// held until the window closes. Every await resumes on the UI thread, so the state needs no lock.
/// </summary>
internal sealed partial class PageViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    /// <summary>Pages kept drawn: a few screens' worth.</summary>
    internal const int MaxKept = 12;

    /// <summary>How long a copy may take before the viewer says it is running.</summary>
    private static readonly TimeSpan CopyNoticeDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>Pixels per page drawn, at most: 64 MB of bitmap. Past it the page is drawn smaller and scaled up.</summary>
    internal const long MaxPixels = 16_000_000;

    private IPageDocument? _document;
    private readonly RowFormat _format;
    private readonly Action<PageViewerViewModel> _closed;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<int, RenderedPage> _kept = [];
    private readonly LinkedList<int> _recent = new();
    private readonly Dictionary<int, int> _wanted = [];
    private (int Index, int Width) _inFlight = (-1, 0);
    private Task _drawing = Task.CompletedTask;
    private bool _drawingRunning;
    private Task? _closing;

    /// <summary>The document's text, when its plugin gives it (docs/adr/0061); null and the viewer cannot search.</summary>
    private IPageText? _text;

    /// <summary>Every match of the text in the bar; null until searched, and again once the text or a choice changes.</summary>
    private FoundMatches<PageFound>? _matches;

    /// <summary>The search that is running; a newer one, Esc or closing cancels it.</summary>
    private CancellationTokenSource? _finding;

    /// <summary>The copy that is running; a newer one or closing cancels it.</summary>
    private CancellationTokenSource? _copying;

    /// <summary>Searches and copies not ended yet: closing waits for them before it lets the document go.</summary>
    private readonly List<Task> _running = [];

    /// <summary>The text of the pages last pointed at or marked, by where it is drawn, and the marks on them.</summary>
    private readonly Dictionary<int, PageTextMap> _maps = [];
    private readonly LinkedList<int> _recentMaps = new();
    private readonly Dictionary<int, PageTextBox[]> _marks = [];

    /// <summary>Pages whose text is wanted; the last asked for is read first.</summary>
    private readonly List<int> _mapsWanted = [];
    private int _mapInFlight = -1;
    private Task _readingText = Task.CompletedTask;
    private bool _readingTextRunning;

    public PageViewerViewModel(IPageDocument document, string name, string location, IReadOnlyList<string> moduleIds, RowFormat format, Action<PageViewerViewModel> closed)
    {
        _document = document;
        _format = format;
        _closed = closed;
        Name = name;
        Location = location;
        ModuleIds = moduleIds;
        FormatName = document.FormatName;
        Pages = document.Pages;
        SizeText = format.Size(document.Length);
        PositionText = format.Strings.ViewerPagesPosition(1, Pages.Count);
        _text = document as IPageText;
        Find = new FindBarViewModel(format.Strings);
        Find.Requested += (_, forward) => _ = FindAsync(forward);
        Find.StopRequested += (_, _) => StopFinding();
        Find.Cleared += (_, _) =>
        {
            _matches = null;
            Found = null;
        };
    }

    /// <summary>A search ended on <see cref="Found"/>: the window brings it into view.</summary>
    public event EventHandler? FoundShown;

    /// <summary>What to find in the document, and what the last search said (docs/adr/0061).</summary>
    public FindBarViewModel Find { get; }

    /// <summary>Whether the document's plugin gives its text: a document of scanned pages, or an older plugin, does not.</summary>
    public bool CanFind => _text is not null;

    /// <summary>The match shown; null when there is none.</summary>
    [ObservableProperty]
    public partial PageFound? Found { get; private set; }

    /// <summary>The page in view, from 0: the first search starts there.</summary>
    public int CurrentPage { get; private set; }

    /// <summary>
    /// Goes to the next match, or the previous one. The first time, every page's text is read and searched at once,
    /// off the UI thread, so the bar can say "3 of 12"; pages are read between the ones being drawn, through the same
    /// lock, and none is kept: only the matches and where they are.
    /// </summary>
    internal Task FindAsync(bool forward)
    {
        Task finding = FindCoreAsync(forward);
        Track(finding);
        return finding;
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

    private async Task FindCoreAsync(bool forward)
    {
        if (_closing is not null || _text is not { } text || !Find.TryMatcher(out ContentMatcher matcher))
        {
            return;
        }

        if (_matches is null)
        {
            StopFinding();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _finding = stop;
            Find.Searching(true);
            int count = Pages.Count;
            CancellationToken token = stop.Token;
            List<PageFound>? all = await Task.Run(() => CollectAsync(text, count, matcher, token));
            if (_finding != stop)
            {
                return;   // a newer search took over, or the viewer closed
            }

            _finding = null;
            Find.Searching(false);
            if (all is null || _closing is not null)
            {
                Find.Say(null);
                return;
            }

            _matches = new FoundMatches<PageFound>(all);
        }

        if (_matches.Count == 0)
        {
            Found = null;
            Find.Say(Strings.ViewerFindNotFound, warning: true);
            return;
        }

        int first = 0;
        while (first < _matches.Count && _matches[first].Page < CurrentPage)
        {
            first++;
        }

        bool wrapped = _matches.Step(forward, first);
        Found = _matches[_matches.Current];
        Find.Say(_matches.Position(Strings, wrapped, forward));
        FoundShown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Every match, page by page; null when cancelled. A page whose text cannot be read has none.</summary>
    private static async Task<List<PageFound>?> CollectAsync(IPageText text, int pages, ContentMatcher matcher, CancellationToken cancellationToken)
    {
        var found = new List<PageFound>();
        for (int page = 0; page < pages; page++)
        {
            switch (await text.ReadTextAsync(page, cancellationToken))
            {
                case PageText read:
                    int from = 0;
                    while (matcher.TryFindNext(read.Text, from, out TextMatch match))
                    {
                        int length = Math.Min(match.Length, read.Boxes.Length - match.Start);
                        PageTextBox[] boxes = length > 0 ? TextLineBoxes.Merge(read.Boxes.Span.Slice(match.Start, length)) : [];
                        found.Add(new PageFound(page, match.Start, match.Length, boxes));
                        from = match.Start + match.Length;
                    }

                    break;
                case Unreadable:
                case Failed:
                    break;
                case Cancelled:
                    return null;
            }
        }

        return found;
    }

    /// <summary>Stops the search that is running: it looks at the token between pages.</summary>
    private void StopFinding() => _finding?.Cancel();

    /// <summary>What is selected; null until something is (docs/adr/0068).</summary>
    [ObservableProperty]
    public partial PageSelection? Selection { get; private set; }

    /// <summary>That a copy is running, or why nothing was copied; null otherwise.</summary>
    [ObservableProperty]
    public partial string? CopyNotice { get; private set; }

    /// <summary>The text of a page was read: a click waiting for it can be answered.</summary>
    public event EventHandler? TextArrived;

    /// <summary>Done when no page's text is being read to select in it.</summary>
    internal Task ReadingText => _readingText;

    public void Select(PagePlace anchor, PagePlace caret)
    {
        if (_text is null)
        {
            return;
        }

        CopyNotice = _copying is null ? null : CopyNotice;
        Selection = new PageSelection(anchor, caret);
    }

    /// <summary>Moves the selection's end to <paramref name="caret"/>; where it began stays.</summary>
    public void ExtendSelection(PagePlace caret) => Select(Selection?.Anchor ?? caret, caret);

    /// <summary>Selects every page's text, read or not.</summary>
    public void SelectAll() => Select(default, new PagePlace(Pages.Count - 1, int.MaxValue));

    /// <summary>
    /// The text of a page by where it is drawn, if it was read; otherwise null, and it is asked for:
    /// <see cref="TextArrived"/> follows. Never read here: PDFium may be busy with a page for a while.
    /// </summary>
    public PageTextMap? MapAt(int page)
    {
        if (_closing is not null || _text is null || page < 0 || page >= Pages.Count)
        {
            return null;
        }

        if (_maps.TryGetValue(page, out PageTextMap? map))
        {
            _recentMaps.Remove(page);
            _recentMaps.AddFirst(page);
            return map;
        }

        if (_mapInFlight != page)
        {
            _mapsWanted.Remove(page);
            _mapsWanted.Add(page);
            if (_mapsWanted.Count > MaxKept)
            {
                _mapsWanted.RemoveAt(0);   // scrolled past long ago: whoever still needs it asks again
            }

            if (!_readingTextRunning)
            {
                _readingTextRunning = true;
                _readingText = ReadMapsAsync();
            }
        }

        return null;
    }

    /// <summary>
    /// The place in the text nearest to a point: above its page, the page's start, and below it, its end. False while
    /// the page's text is not read yet; it is then asked for.
    /// </summary>
    public bool TryPlaceAt(PagePoint point, out PagePlace place)
    {
        place = new PagePlace(point.Page, 0);
        if (point.Y < 0)
        {
            return true;
        }

        if (point.Y > Pages[point.Page].Height)
        {
            place = place with { Index = int.MaxValue };
            return true;
        }

        if (MapAt(point.Page) is not { } map)
        {
            return false;
        }

        place = place with { Index = map.CaretAt(point.X, point.Y) };
        return true;
    }

    /// <summary>What marks the selection on a page; empty while its text is not read yet.</summary>
    public PageTextBox[] MarksOn(int page)
    {
        if (Selection is not { IsEmpty: false } selection || page < selection.Start.Page || page > selection.End.Page)
        {
            return [];
        }

        if (_marks.TryGetValue(page, out PageTextBox[]? marks))
        {
            return marks;
        }

        if (MapAt(page) is not { } map)
        {
            return [];
        }

        marks = map.BoxesOf(
            page == selection.Start.Page ? selection.Start.Index : 0,
            page == selection.End.Page ? selection.End.Index : int.MaxValue);
        _marks[page] = marks;
        return marks;
    }

    partial void OnSelectionChanged(PageSelection? value) => _marks.Clear();

    /// <summary>Reads the text of the pages wanted, one at a time, until none is.</summary>
    private async Task ReadMapsAsync()
    {
        // Never on the caller's stack: marks are asked for during the view's render, as pages are.
        await Task.Yield();
        while (_mapsWanted.Count > 0 && _closing is null && _text is { } text)
        {
            int page = _mapsWanted[^1];
            _mapsWanted.RemoveAt(_mapsWanted.Count - 1);
            _mapInFlight = page;
            CancellationToken token = _stop.Token;
            PageTextMap? map = await Task.Run(() => ReadMapAsync(text, page, token));
            _mapInFlight = -1;
            if (map is null || _closing is not null)
            {
                break;
            }

            _maps[page] = map;
            _recentMaps.AddFirst(page);
            if (_recentMaps.Count > MaxKept)
            {
                int oldest = _recentMaps.Last!.Value;
                _recentMaps.RemoveLast();
                _maps.Remove(oldest);
                _marks.Remove(oldest);
            }

            TextArrived?.Invoke(this, EventArgs.Empty);
        }

        _readingTextRunning = false;
    }

    /// <summary>Null when cancelled. A page whose text cannot be read has none to select; copying it says why.</summary>
    private static async Task<PageTextMap?> ReadMapAsync(IPageText text, int page, CancellationToken cancellationToken)
    {
        PageTextResult read = await text.ReadTextAsync(page, cancellationToken);
        return read switch
        {
            PageText found => new PageTextMap(found),
            Unreadable or Failed => new PageTextMap(new PageText(string.Empty, ReadOnlyMemory<PageTextBox>.Empty)),
            Cancelled => null,
        };
    }

    /// <summary>
    /// The text selected. Null when there is nothing to put on the clipboard; <see cref="CopyNotice"/> or
    /// <see cref="Problem"/> then says why, unless there was no text. Closing the viewer waits for it.
    /// </summary>
    public Task<string?> CopyAsync() => CopyAsync(TextDocumentCopier.MaxChars);

    internal Task<string?> CopyAsync(int maxChars)
    {
        Task<string?> copying = CopyCoreAsync(maxChars);
        Track(copying);
        return copying;
    }

    /// <summary>Stops the copy that is running: it looks at the token between pages.</summary>
    private void StopCopying() => _copying?.Cancel();

    private async Task<string?> CopyCoreAsync(int maxChars)
    {
        if (_closing is not null || _text is not { } text || Selection is not { IsEmpty: false } selection)
        {
            return null;
        }

        StopCopying();
        var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _copying = stop;
        CancellationToken token = stop.Token;
        CopyNotice = null;
        Task<TextCopyResult> reading = Task.Run(() => PageTextCopier.CopyAsync(text, selection.Start, selection.End, Environment.NewLine, maxChars, token).AsTask());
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

    /// <summary>A page was drawn: the view draws again.</summary>
    public event EventHandler? PageArrived;

    /// <summary>The viewer asks its window to close (a plugin it depends on is being unloaded).</summary>
    public event EventHandler? CloseRequested;

    public Strings Strings => _format.Strings;

    /// <summary>The file's name: the window's title. Data, never translated.</summary>
    public string Name { get; }

    /// <summary>Where the file is, as the address bar shows it.</summary>
    public string Location { get; }

    /// <summary>The viewer's module and the providers' on the way to the file: all held while the window is open.</summary>
    public IReadOnlyList<string> ModuleIds { get; }

    /// <summary>An identifier, shown as it is (invariant 11).</summary>
    public string FormatName { get; }

    /// <summary>Every page's size in points, upright.</summary>
    public IReadOnlyList<PageSize> Pages { get; }

    public string SizeText { get; }

    /// <summary>The page at the middle of the view, as the footer says it.</summary>
    [ObservableProperty]
    public partial string PositionText { get; private set; }

    [ObservableProperty]
    public partial string ZoomText { get; private set; } = string.Empty;

    /// <summary>Why a page cannot be drawn, once that happens; null while all is well.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    public Task Closed => _closedSource.Task;

    /// <summary>Done when no page is being drawn.</summary>
    internal Task Drawing => _drawing;

    public bool DependsOn(string moduleId)
    {
        if (_document is null)
        {
            return false;
        }

        foreach (string id in ModuleIds)
        {
            if (id == moduleId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The page at the middle of the view, from 0.</summary>
    public void ShowPosition(int page)
    {
        CurrentPage = page;
        PositionText = Strings.ViewerPagesPosition(page + 1, Pages.Count);
    }

    /// <summary>The view's zoom, as a fraction of the actual size.</summary>
    public void ShowZoom(double zoom) => ZoomText = Strings.ViewerImageZoom(zoom);

    /// <summary>
    /// Page <paramref name="index"/> as drawn so far, at any width (null if never); and a drawing at
    /// <paramref name="width"/> pixels is asked for if the one kept is not that sharp. <see cref="PageArrived"/> follows.
    /// </summary>
    public RenderedPage? PageAt(int index, int width)
    {
        if (_closing is not null || index < 0 || index >= Pages.Count)
        {
            return null;
        }

        width = Math.Max(1, Capped(index, width));
        _kept.TryGetValue(index, out RenderedPage? kept);
        if (kept is not null)
        {
            Touch(index);
        }

        if (kept?.Width != width && _inFlight != (index, width))
        {
            _wanted[index] = width;
            if (!_drawingRunning)
            {
                _drawingRunning = true;
                _drawing = DrawAsync();
            }
        }

        return kept;
    }

    /// <summary>Pages no longer on screen: their pending drawings are dropped.</summary>
    public void Forget(int firstVisible, int lastVisible)
    {
        foreach (int page in _wanted.Keys.ToArray())
        {
            if (page < firstVisible || page > lastVisible)
            {
                _wanted.Remove(page);
            }
        }
    }

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    public Task CloseAsync() => _closing ??= CloseCoreAsync();

    /// <summary>The same as <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    private async Task CloseCoreAsync()
    {
        await _stop.CancelAsync();
        _wanted.Clear();
        _mapsWanted.Clear();
        await _drawing;
        await _readingText;
        Task[] running;
        lock (_running)
        {
            running = [.. _running];
        }

        await Task.WhenAll(running);   // a search or a copy reads the document: it ends, cancelled, before the document goes
        _finding?.Dispose();             // none is left running: each search disposed its own already, a second time is harmless
        _finding = null;
        _copying?.Dispose();
        _copying = null;
        _text = null;
        if (_document is { } document)
        {
            // On the pool: closing waits on the process-wide PDFium lock, maybe behind another window's page.
            _document = null;
            await Task.Run(() => document.DisposeAsync().AsTask());
        }

        foreach (RenderedPage page in _kept.Values)
        {
            page.Bitmap.Dispose();
        }

        _kept.Clear();
        _recent.Clear();
        _maps.Clear();
        _marks.Clear();
        _stop.Dispose();
        _closed(this);
        _closedSource.SetResult();
    }

    /// <summary>The width to draw at, so the page stays within <see cref="MaxPixels"/>.</summary>
    private int Capped(int index, int width)
    {
        PageSize size = Pages[index];
        double height = width * size.Height / size.Width;
        double pixels = width * height;
        return pixels <= MaxPixels ? width : (int)(width * Math.Sqrt(MaxPixels / pixels));
    }

    /// <summary>Draws what is wanted, one page at a time, until nothing is.</summary>
    private async Task DrawAsync()
    {
        // Never on the caller's stack: PageAt runs during the view's render, and a page that is drawn before the await
        // below looks at it would then arrive, replace the bitmap being drawn and invalidate the view, mid-render.
        await Task.Yield();
        while (_wanted.Count > 0 && _closing is null)
        {
            (int index, int width) = First(_wanted);
            _wanted.Remove(index);
            _inFlight = (index, width);
            PageSize size = Pages[index];
            int height = Math.Max(1, (int)Math.Round(width * size.Height / size.Width));
            IPageDocument document = _document!;
            CancellationToken token = _stop.Token;
            (Bitmap? bitmap, PageRenderResult result) = await Task.Run(() => RenderAsync(document, index, width, height, token));
            _inFlight = (-1, 0);
            switch (result)
            {
                case PageRendered when _closing is not null:
                    bitmap!.Dispose();
                    break;
                case PageRendered:
                    Keep(index, new RenderedPage(bitmap!, width));
                    PageArrived?.Invoke(this, EventArgs.Empty);
                    break;
                case Unreadable unreadable:
                    Problem = ViewProblemText.Unreadable(Strings, unreadable.Reason);
                    break;
                case Failed failed:
                    Problem = Strings.ErrorFailed(failed.NativeErrorCode);
                    break;
                case Cancelled:
                    break;
            }
        }

        _drawingRunning = false;
    }

    /// <summary>The page drawn into pooled memory, then copied into a bitmap the app owns.</summary>
    private static async Task<(Bitmap? Bitmap, PageRenderResult Result)> RenderAsync(IPageDocument document, int index, int width, int height, CancellationToken cancellationToken)
    {
        int bytes = checked(width * height * 4);
        byte[] pixels = ArrayPool<byte>.Shared.Rent(bytes);
        try
        {
            PageRenderResult result = await document.RenderAsync(index, width, height, pixels.AsMemory(0, bytes), cancellationToken);
            return result.Value is PageRendered ? (ToBitmap(pixels, width, height), result) : (null, result);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    /// <summary>A bitmap of its own: the constructor copies the pixels, so the pooled array goes back right after.</summary>
    private static Bitmap ToBitmap(byte[] pixels, int width, int height)
    {
        System.Runtime.InteropServices.GCHandle pinned = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pinned.AddrOfPinnedObject(), new PixelSize(width, height), new Vector(96, 96), width * 4);
        }
        finally
        {
            pinned.Free();
        }
    }

    private static (int Index, int Width) First(Dictionary<int, int> wanted)
    {
        foreach (KeyValuePair<int, int> pair in wanted)
        {
            return (pair.Key, pair.Value);
        }

        throw new InvalidOperationException("Called with nothing wanted.");
    }

    private void Keep(int index, RenderedPage page)
    {
        if (_kept.Remove(index, out RenderedPage? old))
        {
            old.Bitmap.Dispose();
        }

        _kept[index] = page;
        Touch(index);
        while (_kept.Count > MaxKept && _recent.Last is { } oldest)
        {
            _recent.RemoveLast();
            if (_kept.Remove(oldest.Value, out RenderedPage? evicted))
            {
                evicted.Bitmap.Dispose();
            }
        }
    }

    private void Touch(int index)
    {
        _recent.Remove(index);
        _recent.AddFirst(index);
    }
}
