using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Startup;

/// <summary>
/// Startup sequencing plus the PLAN.md §4 measurements in the real app. Two numbers when tracing:
/// <list type="bullet">
/// <item><c>main->first-render</c>: process start to the first frame showing the first panel's rows (cold start).</item>
/// <item><c>navigate->render</c>: listing the same directory again with the window up, to the frame showing it.</item>
/// <item><c>navigate->complete</c>: when that frame was a names-only first look, to the frame with the full listing.</item>
/// </list>
/// Log lines are never translated.
/// </summary>
internal static class FirstRenderProbe
{
    /// <summary>Completes once the current content has been rendered (two animation frames).</summary>
    public static Task FirstFrameAsync(TopLevel topLevel, StartupOptions options, PanelViewModel panel)
    {
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AfterRender(topLevel, () =>
        {
            if (options.Trace.Print)
            {
                Print($"startup: main->first-render {Since(options.StartedAt):F1} ms; rows {panel.Rows.Count}; realized {panel.Rows.MaterializedCount}");
            }

            rendered.SetResult();
            return Task.CompletedTask;
        });
        return rendered.Task;
    }

    /// <summary>When tracing: lists the panel's directory again, measures to the frame, and exits if asked.</summary>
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

            if (options.Trace.ExitAfterFirstRender
                && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }

            return Task.CompletedTask;
        });
    }

    private static void AfterRender(TopLevel topLevel, Func<Task> action) =>
        topLevel.RequestAnimationFrame(_ => topLevel.RequestAnimationFrame(async _ => await action()));

    private static double Since(long timestamp) => Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;

    private static void Print(string line) => Console.WriteLine(line);
}
