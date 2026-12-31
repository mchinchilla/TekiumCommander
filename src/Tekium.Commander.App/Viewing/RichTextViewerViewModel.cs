using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// A document of formatted text in a viewer window (docs/adr/0038 §4). The document is plain data the plugin handed
/// over whole: the viewer holds nothing of any plugin, and unloading one never closes it.
/// </summary>
internal sealed partial class RichTextViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    /// <summary>A table longer than this is shown in stretches of this many rows, each built as it comes into view.</summary>
    internal const int RowsPerItem = 20;

    private readonly RowFormat _format;
    private readonly Action<RichTextViewerViewModel> _closed;
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _isClosed;

    /// <summary>Every match of the text in the bar; null until searched, and again once the text or a choice changes.</summary>
    private FoundMatches<DocumentFound>? _matches;

    /// <summary>The search that is running; a newer one, Esc or closing cancels it.</summary>
    private CancellationTokenSource? _finding;

    public RichTextViewerViewModel(RichDocument document, string name, string location, RowFormat format, Action<RichTextViewerViewModel> closed)
    {
        _format = format;
        _closed = closed;
        Name = name;
        Location = location;
        FormatName = document.FormatName;
        SizeText = format.Size(document.Length);
        Items = Flatten(document.Blocks);
        Pictures = new DocumentPictures(format.Strings.ViewerDocumentPictureNotShown);
        Find = new FindBarViewModel(format.Strings);
        Find.Requested += (_, forward) => _ = FindAsync(forward);
        Find.StopRequested += (_, _) => StopFinding();
        Find.Cleared += (_, _) =>
        {
            _matches = null;
            Found = null;
        };
    }

    /// <summary>The viewer asks its window to close.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>A search ended on <see cref="Found"/>: the window brings it into view.</summary>
    public event EventHandler? FoundShown;

    /// <summary>What to find in the document, and what the last search said (docs/adr/0061).</summary>
    public FindBarViewModel Find { get; }

    /// <summary>The match shown; null when there is none.</summary>
    [ObservableProperty]
    public partial DocumentFound? Found { get; private set; }

    /// <summary>What is selected; null until something is (docs/adr/0068).</summary>
    [ObservableProperty]
    public partial DocumentSelection? Selection { get; private set; }

    /// <summary>Why nothing was copied; null otherwise.</summary>
    [ObservableProperty]
    public partial string? CopyNotice { get; private set; }

    /// <summary>The first row of the view on screen, as the window says: the first search starts there.</summary>
    public int ViewTop { get; set; }

    public Strings Strings => _format.Strings;

    /// <summary>The file's name: the window's title. Data, never translated.</summary>
    public string Name { get; }

    /// <summary>Where the file is, as the address bar shows it.</summary>
    public string Location { get; }

    /// <summary>An identifier, shown as it is (invariant 11).</summary>
    public string FormatName { get; }

    public string SizeText { get; }

    /// <summary>What the view lays out, in order.</summary>
    public IReadOnlyList<DocumentItem> Items { get; }

    /// <summary>The document's pictures, decoded as they come into view.</summary>
    public DocumentPictures Pictures { get; }

    /// <summary>The zoom as the footer says it; the window reports it.</summary>
    [ObservableProperty]
    public partial string ZoomText { get; private set; } = string.Empty;

    /// <summary>Done once the window closed and the pictures were let go.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>Never: the document is the app's own data once opened.</summary>
    public bool DependsOn(string moduleId) => false;

    /// <summary>The view's zoom: 1 is the document's own size.</summary>
    public void ShowZoom(double zoom) => ZoomText = Strings.ViewerImageZoom(zoom);

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Goes to the next match, or the previous one, of what <see cref="Find"/> holds. The first time, every match is
    /// found at once, off the UI thread, so the bar can say "3 of 12"; then it only steps.
    /// </summary>
    internal async Task FindAsync(bool forward)
    {
        if (_isClosed || !Find.TryMatcher(out ContentMatcher matcher))
        {
            return;
        }

        if (_matches is null)
        {
            StopFinding();
            using var stop = new CancellationTokenSource();
            _finding = stop;
            Find.Searching(true);
            IReadOnlyList<DocumentItem> items = Items;
            CancellationToken token = stop.Token;
            List<DocumentFound>? all = await Task.Run(() => Collect(items, matcher, token));
            if (_finding != stop)
            {
                return;   // a newer search took over
            }

            _finding = null;
            Find.Searching(false);
            if (all is null || _isClosed)
            {
                Find.Say(null);
                return;
            }

            _matches = new FoundMatches<DocumentFound>(all);
        }

        if (_matches.Count == 0)
        {
            Found = null;
            Find.Say(Strings.ViewerFindNotFound, warning: true);
            return;
        }

        int first = 0;
        while (first < _matches.Count && _matches[first].ItemIndex < ViewTop)
        {
            first++;
        }

        bool wrapped = _matches.Step(forward, first);
        Found = _matches[_matches.Current];
        Find.Say(_matches.Position(Strings, wrapped, forward));
        FoundShown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the search that is running: it looks at the token between rows, so it ends at once.</summary>
    private void StopFinding() => _finding?.Cancel();

    /// <summary>Every match in the document, in reading order; null when cancelled.</summary>
    private static List<DocumentFound>? Collect(IReadOnlyList<DocumentItem> items, ContentMatcher matcher, CancellationToken cancellationToken)
    {
        var found = new List<DocumentFound>();
        var paragraphs = new List<DocumentParagraph>();
        for (int i = 0; i < items.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            paragraphs.Clear();
            items[i].CollectParagraphs(paragraphs);
            for (int p = 0; p < paragraphs.Count; p++)
            {
                string text = DocumentItem.TextOf(paragraphs[p]);
                int from = 0;
                while (matcher.TryFindNext(text, from, out TextMatch match))
                {
                    found.Add(new DocumentFound(i, items[i], p, match.Start, match.Length));
                    from = match.Start + match.Length;
                }
            }
        }

        return found;
    }

    public void Select(DocumentPlace anchor, DocumentPlace caret)
    {
        CopyNotice = null;
        Selection = new DocumentSelection(anchor, caret);
    }

    /// <summary>Moves the selection's end to <paramref name="caret"/>; where it began stays.</summary>
    public void ExtendSelection(DocumentPlace caret) => Select(Selection?.Anchor ?? caret, caret);

    public void SelectAll() => Select(default, DocumentPlace.End);

    /// <summary>
    /// The text selected. Null when there is nothing to put on the clipboard; <see cref="CopyNotice"/> then says why,
    /// unless nothing was selected. Put together off the UI thread; nothing is read, the document is in memory.
    /// </summary>
    public Task<string?> CopyAsync() => CopyAsync(TextDocumentCopier.MaxChars);

    internal async Task<string?> CopyAsync(int maxChars)
    {
        if (_isClosed || Selection is not { IsEmpty: false } selection)
        {
            return null;
        }

        CopyNotice = null;
        IReadOnlyList<DocumentItem> items = Items;
        string? text = await Task.Run(() => DocumentTextCopier.Copy(items, selection, Environment.NewLine, maxChars));
        if (text is null)
        {
            CopyNotice = Strings.ViewerCopyTooLong(maxChars);
        }

        return text is { Length: > 0 } ? text : null;
    }

    public Task CloseAsync()
    {
        if (!_isClosed)
        {
            _isClosed = true;
            StopFinding();
            _finding?.Dispose();   // the search ends on its own token: it finds itself no longer the latest and stops
            _finding = null;
            Pictures.Dispose();
            _closed(this);
            _closedSource.SetResult();
        }

        return Closed;
    }

    /// <summary>The same as <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    private static List<DocumentItem> Flatten(IReadOnlyList<DocumentBlock> blocks)
    {
        var items = new List<DocumentItem>(blocks.Count);
        foreach (DocumentBlock block in blocks)
        {
            if (block.Value is DocumentTable table && table.Rows.Count > RowsPerItem)
            {
                for (int first = 0; first < table.Rows.Count; first += RowsPerItem)
                {
                    items.Add(new DocumentItem(block, first, Math.Min(RowsPerItem, table.Rows.Count - first)) { Index = items.Count });
                }
            }
            else
            {
                items.Add(new DocumentItem(block, 0, block.Value is DocumentTable whole ? whole.Rows.Count : 0) { Index = items.Count });
            }
        }

        return items;
    }
}
