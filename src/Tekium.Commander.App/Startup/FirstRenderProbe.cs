using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Tekium.Commander.Abstractions;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Plugins;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Startup;

/// <summary>
/// Startup sequencing plus the PLAN.md §4 measurements in the real app. Two numbers when tracing:
/// <list type="bullet">
/// <item><c>main->first-render</c>: process start to the first frame showing the first panel's rows (cold start), and
/// the UI language: a language other than English only when its catalog was found (packaging checks it, docs/adr/0025).</item>
/// <item><c>navigate->render</c>: listing the same directory again with the window up, to the frame showing it.</item>
/// <item><c>navigate->complete</c>: when that frame was a names-only first look, to the frame with the full listing.</item>
/// <item><c>plugins</c>: loading the plugins, after the first frame (docs/adr/0018).</item>
/// <item><c>archive enter->render</c>: Enter on an archive to the frame showing its root, first (plugin code not yet
/// run, index built) and again (index cached).</item>
/// </list>
/// Log lines are never translated.
/// </summary>
internal static class FirstRenderProbe
{
    /// <summary>Completes once the current content has been rendered (two animation frames).</summary>
    public static Task FirstFrameAsync(TopLevel topLevel, StartupOptions options, PanelViewModel panel, Strings strings)
    {
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AfterRender(topLevel, () =>
        {
            if (options.Trace.Print)
            {
                Print($"startup: main->first-render {Since(options.StartedAt):F1} ms; rows {panel.Rows.Count}; realized {panel.Rows.MaterializedCount}; language {strings.Language.Name}; window {topLevel.ActualTransparencyLevel}");
            }

            rendered.SetResult();
            return Task.CompletedTask;
        });
        return rendered.Task;
    }

    /// <summary>When tracing: lists the panel's directory again and measures to the frame.</summary>
    public static async Task MeasureNavigationAsync(TopLevel topLevel, StartupOptions options, PanelViewModel panel)
    {
        if (!options.Trace.Print)
        {
            return;
        }

        long navigatedAt = Stopwatch.GetTimestamp();
        await panel.LoadAsync(options.InitialPath);
        LoadTiming load = panel.LastLoad;
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AfterRender(topLevel, () =>
        {
            string look = load.Provisional ? "names only" : "full";
            Print($"startup: navigate->render {Since(navigatedAt):F1} ms, {look} (list {load.ListMilliseconds:F1}, sort {load.SortMilliseconds:F1}, present {load.PresentMilliseconds:F1}); rows {panel.Rows.Count}; realized {panel.Rows.MaterializedCount}");
            shown.SetResult();
            return Task.CompletedTask;
        });
        await shown.Task;
        await panel.Completed;
        AfterRender(topLevel, () =>
        {
            if (load.Provisional)
            {
                Print($"startup: navigate->complete {Since(navigatedAt):F1} ms; rows {panel.Rows.Count}");
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>When tracing: how long loading the plugins took, after the first frame.</summary>
    public static async Task MeasurePluginsAsync(StartupOptions options, AppPlugins plugins)
    {
        long startedAt = Stopwatch.GetTimestamp();
        int loaded = await plugins.LoadAsync();
        if (options.Trace.Print)
        {
            Print($"startup: plugins {loaded} loaded in {Since(startedAt):F1} ms");
        }
    }

    /// <summary>
    /// When tracing with an archive: Enter on it in <paramref name="panel"/> to the frame showing its root, twice,
    /// through the same path a key press takes.
    /// </summary>
    public static async Task MeasureArchiveAsync(TopLevel topLevel, StartupOptions options, PanelViewModel panel)
    {
        if (!options.Trace.Print || options.Trace.Archive is not { } archive || Path.GetDirectoryName(archive) is not { } folder)
        {
            return;
        }

        string name = Path.GetFileName(archive);
        for (int round = 0; round < 2; round++)
        {
            string pass = round == 0 ? "first" : "again";
            await panel.LoadAsync(VfsPath.Local(folder));
            await panel.Completed;
            panel.SelectedIndex = IndexOf(panel, name);
            long enteredAt = Stopwatch.GetTimestamp();
            await panel.OpenSelectedAsync();
            await panel.Completed;
            var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            AfterRender(topLevel, () =>
            {
                string where = panel.Path.Container is null ? "not opened" : $"rows {panel.Rows.Count}";
                Print($"startup: archive enter->render {Since(enteredAt):F1} ms, {pass}; {where}");
                shown.SetResult();
                return Task.CompletedTask;
            });
            await shown.Task;
        }
    }

    /// <summary>Quits when asked to, once every measurement ran.</summary>
    public static void ExitIfAsked(StartupOptions options)
    {
        if (options.Trace.ExitAfterFirstRender
            && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private static int IndexOf(PanelViewModel panel, string name)
    {
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            if (panel.Rows[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    private static void AfterRender(TopLevel topLevel, Func<Task> action) =>
        topLevel.RequestAnimationFrame(_ => topLevel.RequestAnimationFrame(async _ => await action()));

    private static double Since(long timestamp) => Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;

    private static void Print(string line) => Console.WriteLine(line);
}
