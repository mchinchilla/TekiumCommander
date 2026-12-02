namespace Tekium.Commander.App.Startup;

/// <summary>
/// Startup measurement, driven by environment variables (configuration keys and log lines are never translated):
/// <c>TEKIUM_TRACE_STARTUP=1</c> prints timings to stdout; <c>TEKIUM_EXIT_AFTER_FIRST_RENDER=1</c> also quits.
/// </summary>
internal sealed record StartupTrace(bool Print, bool ExitAfterFirstRender)
{
    public static StartupTrace Off { get; } = new(false, false);

    public static StartupTrace FromEnvironment()
    {
        bool exit = Environment.GetEnvironmentVariable("TEKIUM_EXIT_AFTER_FIRST_RENDER") == "1";
        bool print = exit || Environment.GetEnvironmentVariable("TEKIUM_TRACE_STARTUP") == "1";
        return new StartupTrace(print, exit);
    }
}
