using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// One image in a viewer window (docs/adr/0036 §4). Reads the encoded file through the plugin, lets go of the plugin's
/// document, then decodes on the pool. Every await resumes on the UI thread, so the state needs no lock.
/// </summary>
internal sealed partial class ImageViewerViewModel : ObservableObject, IOpenViewer, IAsyncDisposable
{
    private const int ReadChunk = 256 * 1024;

    /// <summary>The plugin's object, only while the file is being read: then the viewer holds nothing of the plugin.</summary>
    private IImageDocument? _document;
    private readonly RowFormat _format;
    private readonly Action<ImageViewerViewModel> _closed;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _loading = Task.CompletedTask;
    private Task? _closing;

    public ImageViewerViewModel(IImageDocument document, string name, string location, IReadOnlyList<string> moduleIds, RowFormat format, Action<ImageViewerViewModel> closed)
    {
        _document = document;
        _format = format;
        _closed = closed;
        Name = name;
        Location = location;
        ModuleIds = moduleIds;
        Encoding = document.Encoding;
        StoredWidth = document.Width;
        StoredHeight = document.Height;
        Orientation = document.Orientation;
        Length = document.Length;
        SizeText = format.Size(document.Length);

        // Upright: a quarter turn swaps the sides.
        bool turned = Orientation is ImageOrientation.Transpose or ImageOrientation.Rotate90 or ImageOrientation.Transverse or ImageOrientation.Rotate270;
        DimensionsText = turned ? format.Strings.ViewerImageDimensions(StoredHeight, StoredWidth) : format.Strings.ViewerImageDimensions(StoredWidth, StoredHeight);
    }

    /// <summary>The viewer asks its window to close (a plugin it depends on is being unloaded).</summary>
    public event EventHandler? CloseRequested;

    public Strings Strings => _format.Strings;

    /// <summary>The file's name: the window's title. Data, never translated.</summary>
    public string Name { get; }

    /// <summary>Where the file is, as the address bar shows it.</summary>
    public string Location { get; }

    /// <summary>The viewer's module and the providers' on the way to the file: held only while reading.</summary>
    public IReadOnlyList<string> ModuleIds { get; }

    public ImageEncoding Encoding { get; }

    /// <summary>The format as the footer shows it: an identifier, never translated (invariant 11).</summary>
    public string EncodingName => Encoding switch
    {
        ImageEncoding.Png => "PNG",
        ImageEncoding.Jpeg => "JPEG",
        ImageEncoding.Gif => "GIF",
        ImageEncoding.Bmp => "BMP",
        ImageEncoding.WebP => "WebP",
        ImageEncoding.Ico => "ICO",
        _ => throw new InvalidOperationException("An encoding the contract added after this app was built."),
    };

    /// <summary>Width in pixels as stored, before <see cref="Orientation"/>.</summary>
    public int StoredWidth { get; }

    /// <summary>Height in pixels as stored, before <see cref="Orientation"/>.</summary>
    public int StoredHeight { get; }

    public ImageOrientation Orientation { get; }

    public long Length { get; }

    public string SizeText { get; }

    /// <summary>The original size, upright: what the image is, whatever was decoded to show it.</summary>
    public string DimensionsText { get; }

    /// <summary>The pixels, once decoded; stored as in the file, the view turns them.</summary>
    [ObservableProperty]
    public partial Bitmap? Image { get; private set; }

    /// <summary>The zoom as the footer says it; the window reports it.</summary>
    [ObservableProperty]
    public partial string ZoomText { get; private set; } = string.Empty;

    /// <summary>Why the image cannot be shown; null while all is well.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>Done once the image is decoded, or once it is known it cannot be.</summary>
    public Task Loaded => _loading;

    /// <summary>Done once the viewer has let go of everything; pending until then.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>Whether the file is still being read through <paramref name="moduleId"/>'s objects.</summary>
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

    /// <summary>Reads and decodes in the background.</summary>
    public void Start() => _loading = LoadAsync();

    /// <summary>The view's zoom, as a fraction of the original size.</summary>
    public void ShowZoom(double zoom) => ZoomText = Strings.ViewerImageZoom(zoom);

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    public Task CloseAsync() => _closing ??= CloseCoreAsync();

    /// <summary>The same as <see cref="CloseAsync"/>.</summary>
    public ValueTask DisposeAsync() => new(CloseAsync());

    private async Task CloseCoreAsync()
    {
        await _stop.CancelAsync();
        await _loading;
        await ReleaseDocumentAsync();
        Image?.Dispose();
        Image = null;
        _stop.Dispose();
        _closed(this);
        _closedSource.SetResult();
    }

    private async Task ReleaseDocumentAsync()
    {
        if (_document is { } document)
        {
            _document = null;
            await document.DisposeAsync();
        }
    }

    private async Task LoadAsync()
    {
        if (!ImageDecoding.Fits(StoredWidth, StoredHeight, Length))
        {
            Problem = Strings.ViewerImageTooLarge(DimensionsText);
            await ReleaseDocumentAsync();
            return;
        }

        IImageDocument document = _document!;
        CancellationToken token = _stop.Token;
        byte[]? content;
        string? problem;
        try
        {
            (content, problem) = await Task.Run(() => ReadAllAsync(document, Length, Strings, token));
        }
        finally
        {
            // Whatever happened, the plugin's object goes back now: the viewer holds nothing of it from here on.
            await ReleaseDocumentAsync();
        }

        if (content is null || _closing is not null)
        {
            Problem = problem;
            return;
        }

        int width = StoredWidth;
        int height = StoredHeight;
        ImageDecodeResult decoded = await Task.Run(() => ImageDecoding.Decode(content, width, height));
        switch (decoded)
        {
            case DecodedImage image when _closing is not null:
                image.Bitmap.Dispose();   // closed while decoding: nobody will show it
                break;
            case DecodedImage image:
                Image = image.Bitmap;
                break;
            case ImageUndecodable:
                Problem = Strings.ErrorUnreadableDamaged;
                break;
        }
    }

    /// <summary>The whole encoded file; or, when it cannot be read, why. Null for both when cancelled.</summary>
    private static async Task<(byte[]? Content, string? Problem)> ReadAllAsync(IImageDocument document, long length, Strings strings, CancellationToken cancellationToken)
    {
        // The length is a hint: the file may have changed since it was listed.
        using var content = new MemoryStream((int)Math.Min(Math.Max(length, 0), ImageDecoding.MaxFileBytes));
        byte[] buffer = new byte[ReadChunk];
        while (true)
        {
            ReadResult read = await document.ReadAsync(buffer, cancellationToken);
            switch (read)
            {
                case BytesRead { Count: 0 }:
                    return (content.ToArray(), null);
                case BytesRead got:
                    if (content.Length + got.Count > ImageDecoding.MaxFileBytes)
                    {
                        return (null, strings.ErrorUnreadableDamaged);
                    }

                    // Into memory: nothing to cancel, and a cancelled write would throw instead of ending the read.
                    await content.WriteAsync(buffer.AsMemory(0, got.Count), CancellationToken.None);
                    break;
                case Unreadable unreadable:
                    return (null, ViewProblemText.Unreadable(strings, unreadable.Reason));
                case Unavailable unavailable:
                    return (null, ViewProblemText.Unavailable(strings, unavailable.Reason));
                case Failed failed:
                    return (null, strings.ErrorFailed(failed.NativeErrorCode));
                case Cancelled:
                    return (null, null);
            }
        }
    }
}
