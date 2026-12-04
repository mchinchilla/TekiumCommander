using Avalonia.Media.Imaging;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.App.Viewing;

/// <summary>
/// The pictures of one document, decoded on the pool when they come into view and kept within a budget (docs/adr/0038
/// §4). A picture on screen is never let go; one scrolled away is, the oldest first, once the budget is spent. One is
/// decoded at a time, and none past the image viewer's limits: a PNG is decoded whole before it is reduced, so a page of
/// large pictures decoding together would add up their peaks (docs/adr/0036 §4). UI thread only.
/// </summary>
/// <param name="notShown">What a picture that cannot be shown says instead.</param>
/// <param name="decode">Decodes one picture to a width; on the pool unless a test says otherwise.</param>
internal sealed class DocumentPictures(string notShown, Func<ReadOnlyMemory<byte>, int, Task<ImageDecodeResult>> decode) : IDisposable
{
    public DocumentPictures(string notShown)
        : this(notShown, (content, width) => Task.Run(() => ImageDecoding.DecodeToWidth(content, width)))
    {
    }

    /// <summary>Pixels kept decoded in all: about 190 MB of bitmaps.</summary>
    internal const long MaxPixels = 48_000_000;

    /// <summary>The widest a picture is decoded: twice its width at 100 % on a 2× screen, for most pictures.</summary>
    internal const int MaxDecodeWidth = 2048;

    private readonly Dictionary<DocumentImage, Entry> _entries = [];
    private Task _decoding = Task.CompletedTask;
    private long _pixels;
    private long _clock;
    private bool _disposed;

    /// <summary>What a picture that cannot be shown says instead.</summary>
    public string NotShown { get; } = notShown;

    /// <summary>How many pictures are decoded now; for tests.</summary>
    internal int Decoded
    {
        get
        {
            int count = 0;
            foreach (Entry entry in _entries.Values)
            {
                count += entry.Bitmap is null ? 0 : 1;
            }

            return count;
        }
    }

    /// <summary>
    /// Why the last picture that could not be shown was not, in the decoder's words; for tests, whose failures must say
    /// what happened. Never shown to the user.
    /// </summary>
    internal string? LastFailure { get; private set; }

    /// <summary>
    /// The picture, decoded at <paramref name="width"/> pixels across or wider; null when it cannot be shown. Holds it
    /// until <see cref="Release"/>.
    /// </summary>
    public Task<Bitmap?> AcquireAsync(DocumentImage image, int width)
    {
        if (!_entries.TryGetValue(image, out Entry? entry))
        {
            // In before the decode starts: one already done when its await looks goes on at once, and fills this entry.
            entry = new Entry();
            _entries[image] = entry;
            entry.Decoding = DecodeAsync(image, Math.Clamp(Math.Min(width, image.PixelWidth), 1, MaxDecodeWidth));
        }

        entry.Uses++;
        entry.LastUse = ++_clock;
        return entry.Decoding;
    }

    /// <summary>The view showing <paramref name="image"/> let go of it.</summary>
    public void Release(DocumentImage image)
    {
        if (_entries.TryGetValue(image, out Entry? entry))
        {
            entry.Uses--;
            Trim();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (Entry entry in _entries.Values)
        {
            entry.Bitmap?.Dispose();
        }

        _entries.Clear();
        _pixels = 0;
    }

    private async Task<Bitmap?> DecodeAsync(DocumentImage image, int width)
    {
        if (image.Encoding is null || image.Content.IsEmpty || image.PixelWidth <= 0 || image.PixelHeight <= 0 || !ImageDecoding.Fits(image.PixelWidth, image.PixelHeight, image.Content.Length))
        {
            return null;
        }

        // After the one before it: every await here resumes on the UI thread, so the chain needs no lock.
        Task previous = _decoding;
        var mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _decoding = mine.Task;
        ImageDecodeResult decoded;
        try
        {
            await previous;
            if (_disposed)
            {
                LastFailure = "closed before decoding";
                return null;
            }

            decoded = await decode(image.Content, width);
        }
        finally
        {
            mine.SetResult();
        }

        switch (decoded)
        {
            case DecodedImage { Bitmap: var bitmap } when _disposed || !_entries.TryGetValue(image, out _):
                bitmap.Dispose();   // the window closed while it decoded
                LastFailure = _disposed ? "closed while decoding" : "let go while decoding";
                return null;
            case DecodedImage { Bitmap: var bitmap }:
                Entry entry = _entries[image];
                entry.Bitmap = bitmap;
                entry.Pixels = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height;
                _pixels += entry.Pixels;
                Trim();
                return bitmap;
            case ImageUndecodable { Why: var why }:
                LastFailure = why;
                return null;
        }

        return null;
    }

    /// <summary>Lets go of pictures no view shows, the least recently shown first, until within the budget.</summary>
    private void Trim()
    {
        while (_pixels > MaxPixels)
        {
            DocumentImage? oldest = null;
            long oldestUse = long.MaxValue;
            foreach ((DocumentImage image, Entry entry) in _entries)
            {
                if (entry.Uses <= 0 && entry.Bitmap is not null && entry.LastUse < oldestUse)
                {
                    oldest = image;
                    oldestUse = entry.LastUse;
                }
            }

            if (oldest is null)
            {
                return;   // all on screen: over budget until some scroll away
            }

            Entry evicted = _entries[oldest];
            _entries.Remove(oldest);
            _pixels -= evicted.Pixels;
            evicted.Bitmap!.Dispose();
        }
    }

    private sealed class Entry
    {
        public Task<Bitmap?> Decoding { get; set; } = Task.FromResult<Bitmap?>(null);

        public Bitmap? Bitmap { get; set; }

        public long Pixels { get; set; }

        public int Uses { get; set; }

        public long LastUse { get; set; }
    }
}
