using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.PdfViewer;

/// <summary>Shows PDF files, drawn by PDFium (docs/adr/0037).</summary>
public sealed class PdfViewerModule : ITekiumModule, IAsyncDisposable
{
    /// <inheritdoc />
    public string Id => "tekium.viewer.pdf";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddViewer(new PdfFileViewer());
    }

    /// <summary>The app closed every document before unloading (docs/adr/0035 §7): PDFium's state can go.</summary>
    public ValueTask DisposeAsync()
    {
        PdfiumLibrary.Shutdown();
        return ValueTask.CompletedTask;
    }
}
