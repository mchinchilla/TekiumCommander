namespace Tekium.Commander.App.Startup;

/// <summary>
/// Startup measurement, driven by environment variables (configuration keys and log lines are never translated):
/// <c>TEKIUM_TRACE_STARTUP=1</c> prints timings to stdout; <c>TEKIUM_EXIT_AFTER_FIRST_RENDER=1</c> also quits;
/// <c>TEKIUM_TRACE_ARCHIVE=&lt;file&gt;</c> also measures Enter on that archive, once loaded plugins can open it.
/// </summary>
internal sealed record StartupTrace(bool Print, bool ExitAfterFirstRender, string? Archive = null)
{
    public static StartupTrace Off { get; } = new(false, false);

    public static StartupTrace FromEnvironment()
    {
        bool exit = Environment.GetEnvironmentVariable("TEKIUM_EXIT_AFTER_FIRST_RENDER") == "1";
        bool print = exit || Environment.GetEnvironmentVariable("TEKIUM_TRACE_STARTUP") == "1";
        string? archive = Environment.GetEnvironmentVariable("TEKIUM_TRACE_ARCHIVE") is { Length: > 0 } file ? Path.GetFullPath(file) : null;
        return new StartupTrace(print, exit, archive);
    }
}
