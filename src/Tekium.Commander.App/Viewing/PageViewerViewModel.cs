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
    public void ShowPosition(int page) => PositionText = Strings.ViewerPagesPosition(page + 1, Pages.Count);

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
        await _drawing;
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
