using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Threading;
using Tekium.Commander.App.Panels;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>PLAN.md §4.5: the panel never binds 100 000 rows. Checked by counting the rows the UI asked for.</summary>
public sealed class VirtualizationTests
{
    [Fact]
    public async Task HundredThousandEntriesRealizeOnlyTheVisibleRows()
    {
        // Shared per assembly (see AssemblyInfo.cs). Disposing a per-test session hangs on Avalonia 12.2.1.
        HeadlessUnitTestSession session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(VirtualizationTests).Assembly);

        (int total, int afterOpen, int afterScroll) = await session.Dispatch(
            () =>
            {
                using var listing = Listings.Of(100_000);
                var rows = new FileRowCollection(listing);
                var list = new ListBox
                {
                    ItemsSource = rows,
                    ItemTemplate = new FuncDataTemplate<FileRow>((_, _) => new TextBlock { Height = 20 }),
                };
                var window = new Window { Width = 800, Height = 600, Content = list };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                int opened = rows.MaterializedCount;

                list.ScrollIntoView(99_999);
                Dispatcher.UIThread.RunJobs();
                int scrolled = rows.MaterializedCount;
                return (rows.Count, opened, scrolled);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(100_000, total);
        Assert.InRange(afterOpen, 1, 200);
        Assert.InRange(afterScroll, afterOpen, 400);
    }
}
