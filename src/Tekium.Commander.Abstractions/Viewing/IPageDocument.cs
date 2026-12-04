namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// A document of pages the plugin draws itself, at any size the app asks (docs/adr/0037). The plugin keeps the file for
/// as long as the document is open; the app owns the pixels.
/// </summary>
public interface IPageDocument : IAsyncDisposable
{
    /// <summary>The format as the footer shows it: an identifier, never translated (<c>PDF</c>).</summary>
    string FormatName { get; }

    /// <summary>The file's length in bytes.</summary>
    long Length { get; }

    /// <summary>Every page's size, in order. Never empty.</summary>
    IReadOnlyList<PageSize> Pages { get; }

    /// <summary>
    /// Draws page <paramref name="index"/> filling <paramref name="width"/> × <paramref name="height"/> pixels, on white.
    /// The pixels are 32-bit BGRA, premultiplied, rows top to bottom with no padding (<c>width × 4</c> bytes each). May
    /// take long and block the calling thread: call it off the UI thread. Calls may come from several threads; the
    /// document serializes them.
    /// </summary>
    /// <param name="index">The page, from 0.</param>
    /// <param name="width">Width in pixels, at least 1.</param>
    /// <param name="height">Height in pixels, at least 1.</param>
    /// <param name="pixels">At least <c>width × height × 4</c> bytes, written from the start.</param>
    /// <param name="cancellationToken">Cancels before drawing starts; the result is then <see cref="Listing.Cancelled"/>.</param>
    ValueTask<PageRenderResult> RenderAsync(int index, int width, int height, Memory<byte> pixels, CancellationToken cancellationToken);
}
