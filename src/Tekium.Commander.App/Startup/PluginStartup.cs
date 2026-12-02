using System.Diagnostics;
using Tekium.Commander.Plugins;

namespace Tekium.Commander.App.Startup;

/// <summary>
/// Loads the plugins next to the executable once the window is up, on the pool: no plugin code runs before the first
/// frame, and the catalog is copy-on-write, so panels keep resolving providers meanwhile (docs/adr/0015, 0018).
/// Outcomes go to the trace log, never translated; a bad plugin never stops the app.
/// </summary>
/// <param name="host">The plugin host over the app's module catalog.</param>
/// <param name="directory">The folder holding one subfolder per plugin.</param>
internal sealed class PluginStartup(PluginHost host, string directory)
{
    /// <summary>Loads every plugin folder and reports each outcome.</summary>
    /// <returns>How many loaded.</returns>
    public async Task<int> LoadAsync()
    {
        List<PluginLoadResult> results = await Task.Run(() => host.LoadAll(directory)).ConfigureAwait(false);
        int loaded = 0;
        foreach (PluginLoadResult result in results)
        {
            switch (result)
            {
                case PluginLoaded ok:
                    loaded++;
                    Trace.TraceInformation("plugins: loaded '{0}'", ok.Id);
                    break;
                case PluginIncompatible incompatible:
                    Trace.TraceWarning("plugins: '{0}' needs contract {1}.{2}", incompatible.Id, incompatible.ContractMajor, incompatible.ContractMinor);
                    break;
                case PluginInvalid invalid:
                    Trace.TraceWarning("plugins: '{0}' is not a plugin: {1}", invalid.Folder, invalid.Problem);
                    break;
                case PluginFailed failed:
                    Trace.TraceError("plugins: '{0}' failed: {1}", failed.Id, failed.Reason);
                    break;
            }
        }

        return loaded;
    }
}
