using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.ImageViewer;

/// <summary>Shows PNG, JPEG, GIF, BMP, WebP and ICO files as images (docs/adr/0036).</summary>
public sealed class ImageViewerModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.viewer.image";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddViewer(new ImageFileViewer());
    }
}
