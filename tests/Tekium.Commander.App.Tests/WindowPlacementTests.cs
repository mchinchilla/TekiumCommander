using Avalonia;
using Avalonia.Controls;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>The window keeps its place on closing (docs/adr/0045): its normal place, even when closed maximized.</summary>
public sealed class WindowPlacementTests
{
    [Fact]
    public async Task ClosingKeepsTheNormalPlaceAndWhetherItWasMaximized()
    {
        var provider = new ScriptedProvider();
        provider.Answer(new Abstractions.Listing.Listed(Listings.With(Listings.Here, "a/")));
        provider.Answer(new Abstractions.Listing.Listed(Listings.With(Listings.Here, "a/")));

        WindowPlacement? normal = null, maximized = null;
        await KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here);
                await harness.ShowAsync();
                harness.Window.Position = new PixelPoint(140, 90);
                harness.Window.Width = 1000;
                harness.Window.Height = 700;
                await WindowHarness.Until(() => harness.ViewModel.Placement is { Width: 1000, Height: 700 });
                harness.ViewModel.SaveSession();
                normal = harness.ViewModel.Settings.Window;

                harness.Window.WindowState = WindowState.Maximized;
                await WindowHarness.Until(() => harness.ViewModel.Placement is { Maximized: true });
                harness.Window.Close();
                maximized = harness.ViewModel.Settings.Window;
                return 0;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(new WindowPlacement(140, 90, 1000, 700, Maximized: false), normal);
        Assert.Equal(new WindowPlacement(140, 90, 1000, 700, Maximized: true), maximized);
    }
}
