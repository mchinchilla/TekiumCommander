using System.Runtime.InteropServices;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Plugin.PdfViewer;

/// <summary>
/// One PDF open in PDFium, over the whole file held in native memory: PDFium reads it synchronously at any offset,
/// which an async or read-in-order handle cannot serve (docs/adr/0037 §2). The memory stays put until disposed.
/// </summary>
internal sealed unsafe class PdfDocument : IPageDocument, IPageText
{
    /// <summary>Pixels per point when mapping characters to the page: a sixteenth of a point is finer than any mark.</summary>
    private const int Precision = 16;

    private readonly VfsPath _path;
    private nint _document;
    private void* _content;

    private PdfDocument(VfsPath path, nint document, void* content, long length, PageSize[] pages)
    {
        _path = path;
        _document = document;
        _content = content;
        Length = length;
        Pages = pages;
    }

    public string FormatName => "PDF";

    public long Length { get; }

    public IReadOnlyList<PageSize> Pages { get; }

    /// <summary>
    /// Opens the PDF in <paramref name="content"/>, which this takes over: freed here on failure, by the document after.
    /// </summary>
    public static OpenViewResult Open(VfsPath path, void* content, long length)
    {
        lock (PdfiumLibrary.Gate)
        {
            PdfiumLibrary.EnsureInitialized();
            nint document = Pdfium.LoadMemDocument64(content, (nuint)length, null);
            if (document == 0)
            {
                uint error = (uint)Pdfium.GetLastError().Value;
                NativeMemory.Free(content);
                return new Unreadable(path, error is Pdfium.ErrorPassword or Pdfium.ErrorSecurity ? UnreadableReason.Encrypted : UnreadableReason.Damaged);
            }

            int count = Pdfium.GetPageCount(document);
            if (count <= 0)
            {
                Pdfium.CloseDocument(document);
                NativeMemory.Free(content);
                return new Unreadable(path, UnreadableReason.Damaged);
            }

            var pages = new PageSize[count];
            for (int i = 0; i < count; i++)
            {
                Pdfium.SizeF size;
                pages[i] = Pdfium.GetPageSizeByIndexF(document, i, &size) != 0 && size.Width > 0 && size.Height > 0
                    ? new PageSize(size.Width, size.Height)
                    : new PageSize(612, 792);   // a page whose box cannot be read: drawn as Letter, blank if need be
            }

#pragma warning disable CA2000 // The receiver of the view owns the document.
            return new PageView(new PdfDocument(path, document, content, length, pages));
#pragma warning restore CA2000
        }
    }

    public ValueTask<PageRenderResult> RenderAsync(int index, int width, int height, Memory<byte> pixels, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Pages.Count);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, (long)width * height * 4, nameof(pixels));
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<PageRenderResult>(new Cancelled());
        }

        using System.Buffers.MemoryHandle pinned = pixels.Pin();
        lock (PdfiumLibrary.Gate)
        {
            if (_document == 0)
            {
                return ValueTask.FromResult<PageRenderResult>(new Cancelled());   // closed meanwhile
            }

            nint page = Pdfium.LoadPage(_document, index);
            if (page == 0)
            {
                return ValueTask.FromResult<PageRenderResult>(new Unreadable(_path, UnreadableReason.Damaged));
            }

            nint bitmap = Pdfium.BitmapCreateEx(width, height, Pdfium.BitmapBgra, pinned.Pointer, width * 4);
            if (bitmap == 0)
            {
                Pdfium.ClosePage(page);
                return ValueTask.FromResult<PageRenderResult>(new Failed(_path, 0));
            }

            _ = Pdfium.BitmapFillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);   // only fails on a null bitmap
            Pdfium.RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, Pdfium.RenderAnnotations);
            Pdfium.BitmapDestroy(bitmap);
            Pdfium.ClosePage(page);
        }

        return ValueTask.FromResult<PageRenderResult>(new PageRendered());
    }

    /// <summary>
    /// The page's text, one box per UTF-16 unit, mapped the way <see cref="RenderAsync"/> draws the page (rotation and
    /// the page's own origin included), so a mark lands on the glyph it marks (docs/adr/0061).
    /// </summary>
    public ValueTask<PageTextResult> ReadTextAsync(int index, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Pages.Count);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<PageTextResult>(new Cancelled());
        }

        PageSize size = Pages[index];
        int width = Math.Max(1, (int)Math.Round(size.Width * Precision));
        int height = Math.Max(1, (int)Math.Round(size.Height * Precision));
        lock (PdfiumLibrary.Gate)
        {
            if (_document == 0)
            {
                return ValueTask.FromResult<PageTextResult>(new Cancelled());   // closed meanwhile
            }

            nint page = Pdfium.LoadPage(_document, index);
            if (page == 0)
            {
                return ValueTask.FromResult<PageTextResult>(new Unreadable(_path, UnreadableReason.Damaged));
            }

            nint text = Pdfium.TextLoadPage(page);
            if (text == 0)
            {
                Pdfium.ClosePage(page);
                return ValueTask.FromResult<PageTextResult>(new PageText(string.Empty, ReadOnlyMemory<PageTextBox>.Empty));
            }

            int count = Math.Max(0, Pdfium.TextCountChars(text));
            var chars = new System.Text.StringBuilder(count);
            var boxes = new List<PageTextBox>(count);
            for (int i = 0; i < count; i++)
            {
                uint unicode = Pdfium.TextGetUnicode(text, i);
                PageTextBox box = Box(page, text, i, width, height);
                if (unicode > 0xFFFF && unicode <= 0x10FFFF)
                {
                    chars.Append(char.ConvertFromUtf32((int)unicode));
                    boxes.Add(box);
                    boxes.Add(box);
                }
                else
                {
                    // A lone surrogate or nothing at all still takes its place, so indices stay with their boxes.
                    chars.Append(unicode is 0 or (>= 0xD800 and <= 0xDFFF) ? '\uFFFD' : (char)unicode);
                    boxes.Add(box);
                }
            }

            Pdfium.TextClosePage(text);
            Pdfium.ClosePage(page);
            return ValueTask.FromResult<PageTextResult>(new PageText(chars.ToString(), boxes.ToArray()));
        }
    }

    /// <summary>Character <paramref name="index"/>'s box, in points from the top left of the page as drawn; empty when it has none.</summary>
    private static PageTextBox Box(nint page, nint text, int index, int width, int height)
    {
        double left, right, bottom, top;
        if (Pdfium.TextGetCharBox(text, index, &left, &right, &bottom, &top) == 0 || right <= left || top <= bottom)
        {
            return default;
        }

        int x1, y1, x2, y2;
        _ = Pdfium.PageToDevice(page, 0, 0, width, height, 0, left, top, &x1, &y1);
        _ = Pdfium.PageToDevice(page, 0, 0, width, height, 0, right, bottom, &x2, &y2);
        return new PageTextBox(
            (float)Math.Min(x1, x2) / Precision,
            (float)Math.Min(y1, y2) / Precision,
            (float)Math.Max(x1, x2) / Precision,
            (float)Math.Max(y1, y2) / Precision);
    }

    /// <summary>Waits for a page being drawn, then closes the document and frees the file's memory.</summary>
    public ValueTask DisposeAsync()
    {
        lock (PdfiumLibrary.Gate)
        {
            if (_document != 0)
            {
                Pdfium.CloseDocument(_document);
                _document = 0;
                NativeMemory.Free(_content);
                _content = null;
            }
        }

        return ValueTask.CompletedTask;
    }
}
