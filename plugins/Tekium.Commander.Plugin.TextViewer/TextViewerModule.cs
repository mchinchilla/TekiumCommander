using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>Shows any file readable as text, whatever its name (docs/adr/0035).</summary>
public sealed class TextViewerModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.viewer.text";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddViewer(new TextFileViewer());
    }
}
