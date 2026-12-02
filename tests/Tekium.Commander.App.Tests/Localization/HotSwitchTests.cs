using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Tekium.Commander.App.Localization;
using Xunit;

namespace Tekium.Commander.App.Tests.Localization;

public sealed class HotSwitchTests
{
    [Fact]
    public async Task CompiledBindingsRefreshOnLanguageSwitch()
    {
        HeadlessUnitTestSession session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(HotSwitchTests).Assembly);

        (string? before, string? after) = await session.Dispatch(
            () =>
            {
                var strings = new Strings(CultureInfo.InvariantCulture);
                var probe = new LanguageProbe { DataContext = strings };
                var window = new Window { Content = probe };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                string? english = probe.HeaderText;

                CultureInfo spanish = CultureInfo.GetCultureInfo("es");
                strings.Use(spanish, RepositoryCatalogs.Open().Load(spanish));
                Dispatcher.UIThread.RunJobs();
                string? translated = probe.HeaderText;
                window.Close();
                return (english, translated);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal("Name", before);
        Assert.Equal("Nombre", after);
    }
}
