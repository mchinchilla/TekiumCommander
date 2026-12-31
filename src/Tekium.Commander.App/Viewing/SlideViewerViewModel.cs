using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Core.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// A presentation in a viewer window (docs/adr/0040 §4). The slides are plain data the plugin handed over whole: the
/// viewer holds nothing of any plugin, and unloading one never closes it.
/// </summary>
internal sealed partial class SlideViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    private readonly RowFormat _format;
    private readonly Action<SlideViewerViewModel> _closed;
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _isClosed;

    /// <summary>Every match of the text in the bar; null until searched, and again once the text or a choice changes.</summary>
    private FoundMatches<SlideFound>? _matches;

    /// <summary>The search that is running; a newer one, Esc or closing cancels it.</summary>
    private CancellationTokenSource? _finding;

    public SlideViewerViewModel(Presentation presentation, string name, string location, RowFormat format, Action<SlideViewerViewModel> closed)
    {
        _format = format;
        _closed = closed;
        Name = name;
        Location = location;
        Presentation = presentation;
        FormatName = presentation.FormatName;
        SizeText = format.Size(presentation.Length);
        Notice = presentation.Incomplete ? format.Strings.ViewerSlidesIncomplete : null;
        Pictures = new DocumentPictures(format.Strings.ViewerDocumentPictureNotShown);
        Find = new FindBarViewModel(format.Strings);
        Find.Requested += (_, forward) => _ = FindAsync(forward);
        Find.StopRequested += (_, _) => StopFinding();
        Find.Cleared += (_, _) =>
        {
            _matches = null;
            Found = null;
        };
        ShowPosition(0);
    }

    /// <summary>The viewer asks its window to close.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>A search ended on <see cref="Found"/>: the window goes to its slide.</summary>
    public event EventHandler? FoundShown;

    /// <summary>What to find in the presentation, and what the last search said (docs/adr/0061).</summary>
    public FindBarViewModel Find { get; }

    /// <summary>The match shown; null when there is none.</summary>
    [ObservableProperty]
    public partial SlideFound? Found { get; private set; }

    /// <summary>What is selected in the slides; null until something is (docs/adr/0068). The notes have their own.</summary>
    [ObservableProperty]
    public partial DocumentSelection? Selection { get; private set; }

    /// <summary>Why nothing was copied; null otherwise.</summary>
    [ObservableProperty]
    public partial string? CopyNotice { get; private set; }

    /// <summary>The slides' text as a selection counts it; put together the first time it is asked for.</summary>
    public SlideTexts Texts => field ??= new SlideTexts(Presentation.Slides);

    public Strings Strings => _format.Strings;

    /// <summary>The file's name: the window's title. Data, never translated.</summary>
    public string Name { get; }

    /// <summary>Where the file is, as the address bar shows it.</summary>
    public string Location { get; }

    public Presentation Presentation { get; }

    /// <summary>An identifier, shown as it is (invariant 11).</summary>
    public string FormatName { get; }

    public string SizeText { get; }

    /// <summary>That part of the file is not shown; null when all of it is.</summary>
    public string? Notice { get; }

    /// <summary>The presentation's pictures, decoded as their slides come into view.</summary>
    public DocumentPictures Pictures { get; }

    /// <summary>The slide in view, from 0.</summary>
    [ObservableProperty]
    public partial int Current { get; private set; }

    /// <summary>The slide in view, as the footer says it.</summary>
    [ObservableProperty]
    public partial string PositionText { get; private set; } = string.Empty;

    /// <summary>The footer's mark for a slide the slide show skips; empty for one it shows.</summary>
    [ObservableProperty]
    public partial string HiddenText { get; private set; } = string.Empty;

    /// <summary>The speaker notes of the slide in view, one paragraph a line; empty when it has none.</summary>
    [ObservableProperty]
    public partial string NotesText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ZoomText { get; private set; } = string.Empty;

    /// <summary>Done once the window closed and the pictures were let go.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>Never: the presentation is the app's own data once opened.</summary>
    public bool DependsOn(string moduleId) => false;

    /// <summary>The slide in the middle of the view, from 0.</summary>
    public void ShowPosition(int slide)
    {
        IReadOnlyList<Slide> slides = Presentation.Slides;
        Current = Math.Clamp(slide, 0, Math.Max(0, slides.Count - 1));
        PositionText = Strings.ViewerSlidesPosition(Current + 1, slides.Count);
        Slide? shown = slides.Count > 0 ? slides[Current] : null;
        HiddenText = shown?.Hidden == true ? Strings.ViewerSlidesHidden : string.Empty;
        NotesText = shown is null ? string.Empty : Notes(shown.Notes);
    }

    /// <summary>The view's zoom, as a fraction of the actual size.</summary>
    public void ShowZoom(double zoom) => ZoomText = Strings.ViewerImageZoom(zoom);

    /// <summary>
    /// Goes to the next match, or the previous one, in the slides' text, their tables and their notes. The first time,
    /// every match is found at once, off the UI thread, so the bar can say "3 of 12"; it starts at the slide shown.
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
            IReadOnlyList<Slide> slides = Presentation.Slides;
            CancellationToken token = stop.Token;
            List<SlideFound>? all = await Task.Run(() => Collect(slides, matcher, token));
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

            _matches = new FoundMatches<SlideFound>(all);
        }

        if (_matches.Count == 0)
        {
            Found = null;
            Find.Say(Strings.ViewerFindNotFound, warning: true);
            return;
        }

        int first = 0;
        while (first < _matches.Count && _matches[first].Slide < Current)
        {
            first++;
        }

        bool wrapped = _matches.Step(forward, first);
        Found = _matches[_matches.Current];
        Find.Say(_matches.Position(Strings, wrapped, forward));
        FoundShown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Where the match shown starts and ends in <see cref="NotesText"/>, when it is in the notes of the slide shown;
    /// null otherwise.
    /// </summary>
    public (int Start, int End)? NotesMatch()
    {
        if (Found is not { Text: null } found || found.Slide != Current || found.Slide >= Presentation.Slides.Count)
        {
            return null;
        }

        IReadOnlyList<DocumentParagraph> notes = Presentation.Slides[found.Slide].Notes;
        int at = 0;
        for (int p = 0; p < found.Paragraph && p < notes.Count; p++)
        {
            at += DocumentItem.TextOf(notes[p]).Length + 1;   // and the line break between paragraphs
        }

        int trimmed = NotesStart(notes);
        int start = Math.Max(0, at + found.Start - trimmed);
        return (start, Math.Min(NotesText.Length, start + found.Length));
    }

    /// <summary>How many characters the notes as shown leave out at their start: they are trimmed.</summary>
    private static int NotesStart(IReadOnlyList<DocumentParagraph> notes)
    {
        int count = 0;
        foreach (DocumentParagraph paragraph in notes)
        {
            string text = DocumentItem.TextOf(paragraph);
            int blank = 0;
            while (blank < text.Length && char.IsWhiteSpace(text[blank]))
            {
                blank++;
            }

            count += blank;
            if (blank < text.Length)
            {
                return count;
            }

            count++;   // the line break after a paragraph of nothing but spaces
        }

        return count;
    }

    /// <summary>Every match in the presentation, slide by slide: its text boxes and tables as listed, then its notes; null when cancelled.</summary>
    private static List<SlideFound>? Collect(IReadOnlyList<Slide> slides, ContentMatcher matcher, CancellationToken cancellationToken)
    {
        var found = new List<SlideFound>();
        for (int s = 0; s < slides.Count; s++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            foreach (SlideElement element in slides[s].Elements)
            {
                switch (element.Content?.Value)
                {
                    case SlideText text:
                        Collect(found, s, text, text.Paragraphs, matcher);
                        break;
                    case SlideTable table:
                        foreach (SlideTableRow row in table.Rows)
                        {
                            foreach (SlideTableCell cell in row.Cells)
                            {
                                Collect(found, s, cell.Text, cell.Text.Paragraphs, matcher);
                            }
                        }

                        break;
                    case SlideObject:
                    case null:
                        break;
                }
            }

            Collect(found, s, null, slides[s].Notes, matcher);
        }

        return found;
    }

    private static void Collect(List<SlideFound> found, int slide, SlideText? text, IReadOnlyList<DocumentParagraph> paragraphs, ContentMatcher matcher)
    {
        for (int p = 0; p < paragraphs.Count; p++)
        {
            string paragraph = DocumentItem.TextOf(paragraphs[p]);
            int from = 0;
            while (matcher.TryFindNext(paragraph, from, out TextMatch match))
            {
                found.Add(new SlideFound(slide, text, p, match.Start, match.Length));
                from = match.Start + match.Length;
            }
        }
    }

    /// <summary>Stops the search that is running: it looks at the token between slides, so it ends at once.</summary>
    private void StopFinding() => _finding?.Cancel();

    public void Select(DocumentPlace anchor, DocumentPlace caret)
    {
        CopyNotice = null;
        Selection = new DocumentSelection(anchor, caret);
    }

    /// <summary>Moves the selection's end to <paramref name="caret"/>; where it began stays.</summary>
    public void ExtendSelection(DocumentPlace caret) => Select(Selection?.Anchor ?? caret, caret);

    /// <summary>Selects the text of every slide, without the notes.</summary>
    public void SelectAll() => Select(default, DocumentPlace.End);

    /// <summary>
    /// The text selected. Null when there is nothing to put on the clipboard; <see cref="CopyNotice"/> then says why,
    /// unless nothing was selected. Put together off the UI thread; nothing is read, the presentation is in memory.
    /// </summary>
    public Task<string?> CopyAsync() => CopyAsync(TextDocumentCopier.MaxChars);

    internal async Task<string?> CopyAsync(int maxChars)
    {
        if (_isClosed || Selection is not { IsEmpty: false } selection)
        {
            return null;
        }

        CopyNotice = null;
        IReadOnlyList<DocumentItem> items = Texts.Items;
        string? text = await Task.Run(() => DocumentTextCopier.Copy(items, selection, Environment.NewLine, maxChars));
        if (text is null)
        {
            CopyNotice = Strings.ViewerCopyTooLong(maxChars);
        }

        return text is { Length: > 0 } ? text : null;
    }

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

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

    private static string Notes(IReadOnlyList<DocumentParagraph> paragraphs)
    {
        var text = new System.Text.StringBuilder();
        foreach (DocumentParagraph paragraph in paragraphs)
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            foreach (DocumentRun run in paragraph.Runs)
            {
                text.Append(run.Text);
            }
        }

        return text.ToString().Trim();
    }
}
