using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.XlsxViewer;

/// <summary>Shows workbooks as sheets of cells (docs/adr/0039).</summary>
public sealed class XlsxViewerModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.viewer.xlsx";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddViewer(new XlsxFileViewer());
    }
}
