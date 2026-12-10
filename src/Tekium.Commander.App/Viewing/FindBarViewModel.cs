using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Search;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// The find bar of a viewer (docs/adr/0061): the text and how to match it, the same choices and the same rules as
/// finding text in files, and what the last search said. It only asks; the viewer it belongs to does the finding,
/// each over its own kind of document.
/// </summary>
internal sealed partial class FindBarViewModel(Strings strings) : ObservableObject
{
    /// <summary>Built from the fields when a search needs it; dropped when one of them changes.</summary>
    private ContentMatcher? _matcher;

    /// <summary>A search is asked for: forward (true) or back.</summary>
    public event EventHandler<bool>? Requested;

    /// <summary>The bar closed, or what to find changed: the match shown belongs to no search any more.</summary>
    public event EventHandler? Cleared;

    /// <summary>The running search is asked to stop.</summary>
    public event EventHandler? StopRequested;

    public Strings Strings { get; } = strings;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CaseSensitive { get; set; }

    [ObservableProperty]
    public partial bool WholeWords { get; set; }

    /// <summary>The text is a regular expression. Whole words do not apply then: the expression says it itself.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMatchWholeWords))]
    public partial bool Regex { get; set; }

    /// <summary>What the last search said; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    /// <summary>Whether <see cref="Status"/> is bad news: not found, an expression that does not parse.</summary>
    [ObservableProperty]
    public partial bool IsWarning { get; private set; }

    /// <summary>A search is running: Esc stops it before it closes anything.</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    public bool CanMatchWholeWords => !Regex;

    public void Open() => IsOpen = true;

    /// <summary>Hides the bar and forgets the match; the text stays for the next time.</summary>
    public void Close()
    {
        Stop();
        IsOpen = false;
        Say(null);
        Cleared?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the search that is running, if any.</summary>
    public void Stop()
    {
        if (IsSearching)
        {
            StopRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Opens the bar with what Find files searched for, so the viewer goes on from there.</summary>
    public void Use(ContentQuery query)
    {
        Text = query.Text;
        CaseSensitive = query.CaseSensitive;
        WholeWords = query.WholeWords;
        Regex = query.Regex;
        Open();
    }

    /// <summary>Asks the viewer for the next match, or the previous one. Nothing happens without a text.</summary>
    public void Request(bool forward)
    {
        if (Text.Length > 0)
        {
            Requested?.Invoke(this, forward);
        }
    }

    /// <summary>
    /// The text to find, ready to use. False when there is none or it is an expression that does not parse; the status
    /// then says so.
    /// </summary>
    public bool TryMatcher(out ContentMatcher matcher)
    {
        if (_matcher is null)
        {
            switch (ContentMatcher.Create(new ContentQuery(Text, CaseSensitive, WholeWords && !Regex, Regex, SearchEncodings.Utf8)))
            {
                case ContentMatcherReady ready:
                    _matcher = ready.Matcher;
                    break;
                case ContentPatternInvalid { Reason: { } reason }:
                    Say(Strings.SearchErrorPattern(reason), warning: true);
                    break;
                case ContentPatternInvalid:
                    break;   // no text: nothing to find and nothing to say
            }
        }

        matcher = _matcher!;
        return _matcher is not null;
    }

    public void Say(string? status, bool warning = false)
    {
        Status = status;
        IsWarning = warning && status is not null;
    }

    /// <summary>A search started (true) or ended.</summary>
    public void Searching(bool searching)
    {
        IsSearching = searching;
        if (searching)
        {
            Say(Strings.ViewerFindSearching);
        }
    }

    partial void OnTextChanged(string value) => Forget();

    partial void OnCaseSensitiveChanged(bool value) => Forget();

    partial void OnWholeWordsChanged(bool value) => Forget();

    partial void OnRegexChanged(bool value) => Forget();

    private void Forget()
    {
        _matcher = null;
        Stop();
        Say(null);
        Cleared?.Invoke(this, EventArgs.Empty);
    }
}
