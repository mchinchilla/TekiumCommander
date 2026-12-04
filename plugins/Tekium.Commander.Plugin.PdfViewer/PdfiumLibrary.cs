namespace Tekium.Commander.Plugin.PdfViewer;

/// <summary>
/// PDFium's global state: initialized on first use, destroyed when the module shuts down (docs/adr/0037). One lock for
/// the process: PDFium is not thread-safe, not even across documents.
/// </summary>
internal static class PdfiumLibrary
{
    /// <summary>Held around every PDFium call.</summary>
    public static readonly Lock Gate = new();

    private static bool s_initialized;

    /// <summary>Initializes PDFium if needed. Call with <see cref="Gate"/> held.</summary>
    public static void EnsureInitialized()
    {
        if (!s_initialized)
        {
            Pdfium.InitLibrary();
            s_initialized = true;
        }
    }

    /// <summary>Releases PDFium's global state; the native library itself stays loaded in the process.</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            if (s_initialized)
            {
                Pdfium.DestroyLibrary();
                s_initialized = false;
            }
        }
    }
}
