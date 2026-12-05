using System.Diagnostics;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Plugins;

namespace Tekium.Commander.App.Plugins;

/// <summary>
/// The app's plugins. Loads the ones next to the executable once the window is up, on the pool: no plugin code runs
/// before the first frame, and the catalog is copy-on-write, so panels keep resolving providers meanwhile
/// (docs/adr/0015, 0018). Unloads one after letting go of everything it gave the app (docs/adr/0020). Outcomes go to
/// the trace log, never translated; a bad plugin never stops the app.
/// </summary>
/// <param name="host">The plugin host over the app's module catalog.</param>
/// <param name="directories">The folders holding one subfolder per plugin, bundled first (docs/adr/0025 §2).</param>
internal sealed class AppPlugins(PluginHost host, params string[] directories)
{
    private readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes once the plugins at startup have loaded, or failed to. Until then a file name says nothing about what
    /// opens it: an archive's format may not be registered yet (docs/adr/0018, 0048).
    /// </summary>
    public Task Loaded => _loaded.Task;

    /// <summary>Loads every plugin folder and reports each outcome.</summary>
    /// <returns>How many loaded.</returns>
    public async Task<int> LoadAsync()
    {
        List<PluginLoadResult> results;
        try
        {
            results = await Task.Run(() => host.LoadAll(directories)).ConfigureAwait(false);
        }
        finally
        {
            _loaded.TrySetResult();
        }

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
                    Trace.TraceWarning("plugins: '{0}' not loaded: {1}", invalid.Folder, invalid.Problem);
                    break;
                case PluginFailed failed:
                    Trace.TraceError("plugins: '{0}' failed: {1}", failed.Id, failed.Reason);
                    break;
            }
        }

        return loaded;
    }

    /// <summary>
    /// Unloads plugin <paramref name="id"/> from a running app: waits for running operations (they may hold the
    /// plugin's handles), removes its registrations, lets the module shut down (docs/adr/0022), and moves any panel left
    /// inside one of its paths out: to the folder holding the archive, or home from a server. Viewers it opened close first. Its context is collected once the returned reference dies; alive afterwards is a leak.
    /// </summary>
    /// <param name="id">The plugin's id.</param>
    /// <param name="window">The panels and operations that may still use it.</param>
    /// <returns>Unloading, with a weak reference to the context; or not loaded.</returns>
    public async Task<PluginUnloadResult> UnloadAsync(string id, MainWindowViewModel window)
    {
        ArgumentNullException.ThrowIfNull(window);
        await window.Operations.Settled;

        // Its viewers' windows close and let go of their files first: a document is the plugin's object (docs/adr/0035 §7).
        if (window.Viewers is { } viewers)
        {
            await viewers.CloseFromAsync(id);
        }

        PluginUnloadResult result = await host.UnloadAsync(id);
        if (result.Value is PluginUnloading unloading)
        {
            if (unloading.ShutdownProblem is { } problem)
            {
                Trace.TraceWarning("plugins: '{0}' did not shut down cleanly: {1}", id, problem);
            }

            Trace.TraceInformation("plugins: unloaded '{0}'", id);
            // Every tab, on screen or not: one left inside an unloaded archive would hold its path (docs/adr/0041).
            foreach (PanelViewModel panel in window.AllPanels.ToArray())
            {
                await panel.LeaveUnservedAsync();
            }
        }

        return result;
    }
}
