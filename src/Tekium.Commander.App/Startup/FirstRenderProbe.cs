using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Tekium.Commander.App.ViewModels;

namespace Tekium.Commander.App.Startup;

/// <summary>
/// Measures the PLAN.md §4 budgets in the real app. Two numbers:
/// <list type="bullet">
/// <item><c>main->first-render</c>: process start to the first frame showing rows (cold-start budget).</item>
/// <item><c>navigate->render</c>: listing the same directory again with the window already up, to the frame showing
/// it. This is the listing budget; the first frame of a new window has a fixed cost of its own.</item>
/// </list>
/// Waits two animation frames so the frame with the rows has been rendered. Log lines are never translated.
/// </summary>
internal static class FirstRenderProbe
{
    public static void Report(TopLevel topLevel, StartupOptions options, PanelViewModel panel)
    {
        if (!options.Trace.Print)
        {
            return;
        }

        AfterRender(topLevel, async () =>
        {
            Print($"startup: main->first-render {Since(options.StartedAt):F1} ms; rows {panel.Rows.Count}; realized {panel.Rows.MaterializedCount}");

            long navigatedAt = Stopwatch.GetTimestamp();
            await panel.LoadAsync(options.InitialPath);
            AfterRender(topLevel, () =>
            {
                Print($"startup: navigate->render {Since(navigatedAt):F1} ms; rows {panel.Rows.Count}; realized {panel.Rows.MaterializedCount}");
                if (options.Trace.ExitAfterFirstRender
                    && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.Shutdown();
                }

                return Task.CompletedTask;
            });
        });
    }

    private static void AfterRender(TopLevel topLevel, Func<Task> action) =>
        topLevel.RequestAnimationFrame(_ => topLevel.RequestAnimationFrame(async _ => await action()));

    private static double Since(long timestamp) => Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;

    private static void Print(string line) => Console.WriteLine(line);
}
