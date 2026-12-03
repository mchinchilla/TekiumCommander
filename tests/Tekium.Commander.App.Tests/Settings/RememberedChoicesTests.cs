using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Tests.Localization;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests.Settings;

/// <summary>The toolbar's language and hidden-files choices, remembered (docs/adr/0029). Nothing here is saved to disk.</summary>
public sealed class RememberedChoicesTests
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    [Fact]
    public async Task WithNothingPickedTheSelectorFollowsTheSystem()
    {
        (bool first, bool selected, string? saved) = await InWindow(null, harness =>
        {
            MainWindowViewModel vm = harness.ViewModel;
            vm.LoadLanguages();
            return Task.FromResult((vm.Languages[0].FollowsSystem, ReferenceEquals(vm.SelectedLanguage, vm.Languages[0]), vm.Settings.Language));
        });

        Assert.True(first);
        Assert.True(selected);
        Assert.Null(saved);
    }

    [Fact]
    public async Task ASavedPickIsWhatTheSelectorShows()
    {
        var settings = AppSettings.Default with { Language = "es" };

        string? shown = await InWindow(settings, harness =>
        {
            MainWindowViewModel vm = harness.ViewModel;
            vm.Strings.Use(Spanish, RepositoryCatalogs.Open().Load(Spanish));   // what Composition does at startup
            vm.LoadLanguages();
            return Task.FromResult(vm.SelectedLanguage?.Culture?.Name);
        });

        Assert.Equal("es", shown);
    }

    [Fact]
    public async Task PickingALanguageSavesItAndTheSystemEntryForgetsIt()
    {
        (string? picked, string afterPick, string? back, string afterBack) = await InWindow(null, harness =>
        {
            MainWindowViewModel vm = harness.ViewModel;
            vm.LoadLanguages();
            vm.SelectedLanguage = vm.Languages.First(o => o.Culture?.Name == "es");
            string? savedPick = vm.Settings.Language;
            string pickedName = vm.Strings.PanelColumnName;
            vm.SelectedLanguage = vm.Languages[0];
            return Task.FromResult((savedPick, pickedName, vm.Settings.Language, vm.Strings.PanelColumnName));
        }, system: CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("es", picked);
        Assert.Equal("Nombre", afterPick);
        Assert.Null(back);
        Assert.Equal("Name", afterBack);
    }

    [Fact]
    public async Task PickingTheLanguageAlreadyShownStillStopsFollowingTheSystem()
    {
        (string? saved, string language) = await InWindow(null, harness =>
        {
            MainWindowViewModel vm = harness.ViewModel;
            vm.LoadLanguages();
            vm.SelectedLanguage = vm.Languages.First(o => o.Culture?.Name == "en");
            return Task.FromResult((vm.Settings.Language, vm.Strings.Language.Name));
        }, system: CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("en", saved);
        Assert.Equal("en", language);
    }

    [Fact]
    public async Task TheSystemEntryIsRelabelledInTheNewLanguage()
    {
        (string before, string after) = await InWindow(null, harness =>
        {
            MainWindowViewModel vm = harness.ViewModel;
            vm.LoadLanguages();
            string english = vm.Languages[0].DisplayName;
            vm.SelectedLanguage = vm.Languages.First(o => o.Culture?.Name == "es");
            return Task.FromResult((english, vm.Languages[0].DisplayName));
        });

        Assert.Equal("Same as system", before);
        Assert.Equal("Como el sistema", after);
    }

    [Fact]
    public async Task SavedHiddenFilesAreShownFromTheFirstListing()
    {
        var settings = AppSettings.Default with { ShowHidden = true };

        (bool toolbar, bool left, bool right, string[] names) = await InWindow(settings, async harness =>
        {
            MainWindowViewModel vm = harness.ViewModel;
            await harness.ShowAsync();
            await WindowHarness.Until(() => vm.Left.Rows.Count > 1);
            string[] shown = harness.Window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
            return (vm.ShowHidden, vm.Left.ShowHidden, vm.Right.ShowHidden, shown);
        });

        Assert.True(toolbar);
        Assert.True(left);
        Assert.True(right);
        Assert.Contains(".hidden", names);
    }

    [Fact]
    public async Task TogglingHiddenFilesIsSaved()
    {
        (bool on, bool off) = await InWindow(null, harness =>
        {
            MainWindowViewModel vm = harness.ViewModel;
            vm.ShowHidden = true;
            bool saved = vm.Settings.ShowHidden;
            vm.ShowHidden = false;
            return Task.FromResult((saved, vm.Settings.ShowHidden));
        });

        Assert.True(on);
        Assert.False(off);
    }

    private static Task<T> InWindow<T>(AppSettings? settings, Func<WindowHarness, Task<T>> act, CultureInfo? system = null)
    {
        var provider = new ScriptedProvider();
        for (int i = 0; i < 2; i++)
        {
            provider.Answer(new Listed(Listings.With(Listings.Here, "docs/", "README.md", ".hidden")));
        }

        return KeyboardTests.Session().Dispatch(
            async () =>
            {
                using var harness = new WindowHarness(provider, Listings.Here, settings, system);
                T result = await act(harness);
                Dispatcher.UIThread.RunJobs();
                return result;
            },
            TestContext.Current.CancellationToken);
    }
}
