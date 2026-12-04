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
internal sealed unsafe class PdfDocument : IPageDocument
{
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
