using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.PptxViewer;

/// <summary>Shows presentations as slides (docs/adr/0040).</summary>
public sealed class PptxViewerModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.viewer.pptx";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddViewer(new PptxFileViewer());
    }
}
