using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.MarkdownViewer;

/// <summary>Shows Markdown as formatted text (docs/adr/0051).</summary>
public sealed class MarkdownViewerModule : ITekiumModule
{
    /// <inheritdoc />
    public string Id => "tekium.viewer.markdown";

    /// <inheritdoc />
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddViewer(new MarkdownFileViewer());
    }
}
