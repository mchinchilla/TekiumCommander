using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Tests.Viewing;

internal sealed class ViewerModule(string id, params IFileViewer[] viewers) : ITekiumModule
{
    public string Id { get; } = id;

    public void Register(IModuleRegistry registry)
    {
        foreach (IFileViewer viewer in viewers)
        {
            registry.AddViewer(viewer);
        }
    }
}
