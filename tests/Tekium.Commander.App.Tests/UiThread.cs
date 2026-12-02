using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>
/// Runs a test body on the headless UI thread. The panel view model is single-threaded by design: in the app its
/// continuations return to the UI thread, so it never sees two of its own steps at once. Without this a test runs it
/// with continuations on the pool, which races steps the app keeps in order.
/// </summary>
internal static class UiThread
{
    public static Task Run(Func<Task> body) =>
        KeyboardTests.Session().Dispatch(
            async () =>
            {
                await body();
                return 0;
            },
            TestContext.Current.CancellationToken);
}
