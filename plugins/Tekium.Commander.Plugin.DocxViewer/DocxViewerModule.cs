using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.DocxViewer;

/// <summary>Shows Word documents as formatted text (docs/adr/0038).</summary>
public sealed class DocxViewerModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.viewer.docx";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddViewer(new DocxFileViewer());
    }
}
