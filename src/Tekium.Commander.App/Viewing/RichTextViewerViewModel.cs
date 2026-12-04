using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;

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
    }

    /// <summary>The viewer asks its window to close.</summary>
    public event EventHandler? CloseRequested;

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

    private static List<DocumentItem> Flatten(IReadOnlyList<DocumentBlock> blocks)
    {
        var items = new List<DocumentItem>(blocks.Count);
        foreach (DocumentBlock block in blocks)
        {
            if (block.Value is DocumentTable table && table.Rows.Count > RowsPerItem)
            {
                for (int first = 0; first < table.Rows.Count; first += RowsPerItem)
                {
                    items.Add(new DocumentItem(block, first, Math.Min(RowsPerItem, table.Rows.Count - first)));
                }
            }
            else
            {
                items.Add(new DocumentItem(block, 0, block.Value is DocumentTable whole ? whole.Rows.Count : 0));
            }
        }

        return items;
    }
}
