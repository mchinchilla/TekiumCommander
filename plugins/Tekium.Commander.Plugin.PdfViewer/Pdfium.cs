using System.Runtime.InteropServices;

// The plugin's load context resolves "pdfium" first, from the plugin's own runtimes/ folder through its .deps.json
// (PluginLoadContext.LoadUnmanagedDll). Should that ever fail, the fallback search stays in the system's safe
// directories, never the current one.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]

namespace Tekium.Commander.Plugin.PdfViewer;

/// <summary>
/// The few PDFium functions the viewer needs (fpdfview.h). PDFium is not thread-safe: every call goes through
/// <see cref="PdfiumLibrary.Gate"/>.
/// </summary>
internal static partial class Pdfium
{
    private const string Library = "pdfium";

    public const int BitmapBgra = 4;

    /// <summary>FPDF_ANNOT: draw annotations (form fields, stamps) as a reader would.</summary>
    public const int RenderAnnotations = 0x01;

    public const uint ErrorFile = 2;
    public const uint ErrorFormat = 3;
    public const uint ErrorPassword = 4;
    public const uint ErrorSecurity = 5;

    [LibraryImport(Library, EntryPoint = "FPDF_InitLibrary")]
    public static partial void InitLibrary();

    [LibraryImport(Library, EntryPoint = "FPDF_DestroyLibrary")]
    public static partial void DestroyLibrary();

    [LibraryImport(Library, EntryPoint = "FPDF_LoadMemDocument64")]
    public static unsafe partial nint LoadMemDocument64(void* data, nuint size, byte* password);

    [LibraryImport(Library, EntryPoint = "FPDF_CloseDocument")]
    public static partial void CloseDocument(nint document);

    /// <summary>An <c>unsigned long</c>: 32 bits on Windows, 64 elsewhere.</summary>
    [LibraryImport(Library, EntryPoint = "FPDF_GetLastError")]
    public static partial CULong GetLastError();

    [LibraryImport(Library, EntryPoint = "FPDF_GetPageCount")]
    public static partial int GetPageCount(nint document);

    [LibraryImport(Library, EntryPoint = "FPDF_GetPageSizeByIndexF")]
    public static unsafe partial int GetPageSizeByIndexF(nint document, int index, SizeF* size);

    [LibraryImport(Library, EntryPoint = "FPDF_LoadPage")]
    public static partial nint LoadPage(nint document, int index);

    [LibraryImport(Library, EntryPoint = "FPDF_ClosePage")]
    public static partial void ClosePage(nint page);

    [LibraryImport(Library, EntryPoint = "FPDFBitmap_CreateEx")]
    public static unsafe partial nint BitmapCreateEx(int width, int height, int format, void* firstScan, int stride);

    [LibraryImport(Library, EntryPoint = "FPDFBitmap_FillRect")]
    public static partial int BitmapFillRect(nint bitmap, int left, int top, int width, int height, uint color);

    [LibraryImport(Library, EntryPoint = "FPDFBitmap_Destroy")]
    public static partial void BitmapDestroy(nint bitmap);

    [LibraryImport(Library, EntryPoint = "FPDF_RenderPageBitmap")]
    public static partial void RenderPageBitmap(nint bitmap, nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    /// <summary>Maps a point of the page (PDF units, bottom left origin) to the pixels of a page drawn at a size.</summary>
    [LibraryImport(Library, EntryPoint = "FPDF_PageToDevice")]
    public static unsafe partial int PageToDevice(nint page, int startX, int startY, int sizeX, int sizeY, int rotate, double pageX, double pageY, int* deviceX, int* deviceY);

    [LibraryImport(Library, EntryPoint = "FPDFText_LoadPage")]
    public static partial nint TextLoadPage(nint page);

    [LibraryImport(Library, EntryPoint = "FPDFText_ClosePage")]
    public static partial void TextClosePage(nint textPage);

    [LibraryImport(Library, EntryPoint = "FPDFText_CountChars")]
    public static partial int TextCountChars(nint textPage);

    /// <summary>A character as a code point; PDFium counts characters, not UTF-16 units.</summary>
    [LibraryImport(Library, EntryPoint = "FPDFText_GetUnicode")]
    public static partial uint TextGetUnicode(nint textPage, int index);

    [LibraryImport(Library, EntryPoint = "FPDFText_GetCharBox")]
    public static unsafe partial int TextGetCharBox(nint textPage, int index, double* left, double* right, double* bottom, double* top);

    /// <summary>FS_SIZEF.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF
    {
        public float Width;
        public float Height;
    }
}
