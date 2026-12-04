using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;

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
        ShowPosition(0);
    }

    /// <summary>The viewer asks its window to close.</summary>
    public event EventHandler? CloseRequested;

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

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    public Task CloseAsync()
    {
        if (!_isClosed)
        {
            _isClosed = true;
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
