using System.Globalization;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Settings;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Packing;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests.Settings;

/// <summary>Every change is saved at once (docs/adr/0028); in a temporary folder, never the user's.</summary>
public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tekium-settings-vm-").FullName;

    private string FilePath => Path.Join(_directory, "settings.json");

    [Fact]
    public void NoFileStartsWithTheDefaultsAndWritesNothing()
    {
        SettingsViewModel settings = Load();

        Assert.Equal(AppearanceSettings.Default, settings.Appearance);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void AChangeIsSavedAtOnceAndReadNextTime()
    {
        SettingsViewModel settings = Load();

        settings.CornersIndex = (int)CornerStyle.Square;
        settings.DensityIndex = (int)RowDensity.Compact;

        Assert.False(settings.NotSaved);
        Assert.Equal(new AppearanceSettings(WindowMaterial.Solid, CornerStyle.Square, RowDensity.Compact), Load().Appearance);
    }

    [Fact]
    public void AnIndexOutOfRangeIsIgnored()
    {
        // A combo box clears its selection to -1 while its items change.
        SettingsViewModel settings = Load();

        settings.MaterialIndex = -1;
        settings.DensityIndex = 7;

        Assert.Equal(AppearanceSettings.Default, settings.Appearance);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void AMalformedFileGivesTheDefaults()
    {
        File.WriteAllText(FilePath, "{ \"appearance\": ");

        Assert.Equal(AppearanceSettings.Default, Load().Appearance);
    }

    [Fact]
    public void AFailedSaveIsShownAndTheChoiceHolds()
    {
        Directory.CreateDirectory(FilePath);   // a folder where the file should go
        SettingsViewModel settings = Load();

        settings.DensityIndex = (int)RowDensity.Comfortable;

        Assert.True(settings.NotSaved);
        Assert.Equal(RowDensity.Comfortable, settings.Appearance.Density);
    }

    [Fact]
    public void TheLanguageAndHiddenFilesAreSavedWithTheLook()
    {
        SettingsViewModel settings = Load();
        settings.CornersIndex = (int)CornerStyle.Square;

        settings.ChooseLanguage("es");
        settings.ChooseShowHidden(true);

        SettingsViewModel next = Load();
        Assert.Equal("es", next.Language);
        Assert.True(next.ShowHidden);
        Assert.Equal(CornerStyle.Square, next.Appearance.Corners);
    }

    [Fact]
    public void GoingBackToTheSystemLanguageForgetsThePick()
    {
        SettingsViewModel settings = Load();
        settings.ChooseLanguage("es");

        settings.ChooseLanguage(null);

        Assert.Null(Load().Language);
    }

    [Fact]
    public void ChoosingWhatIsAlreadySavedWritesNothing()
    {
        SettingsViewModel settings = Load();

        settings.ChooseLanguage(null);
        settings.ChooseShowHidden(false);

        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData("0.5.0+32ff5f", "Version 0.5.0 (32ff5f)")]
    [InlineData("0.5.0+32ff5f-dirty", "Version 0.5.0 (32ff5f-dirty)")]
    [InlineData("0.5.0", "Version 0.5.0")]
    [InlineData(null, "")]
    public void TheVersionLineCarriesTheCommit(string? version, string expected)
    {
        var settings = new SettingsViewModel(new Strings(CultureInfo.InvariantCulture), null, AppSettings.Default) { Version = version };

        Assert.Equal(expected, settings.VersionText);
    }

    [Fact]
    public void ChoosingTheSameWindowPlaceAgainWritesNothing()
    {
        SettingsViewModel settings = Load();
        var place = new WindowPlacement(10, 20, 900, 600, Maximized: false);

        settings.ChooseWindow(place);
        DateTime written = File.GetLastWriteTimeUtc(FilePath);
        File.SetLastWriteTimeUtc(FilePath, written.AddMinutes(-5));
        settings.ChooseWindow(place with { });

        Assert.Equal(place, Load().Window);
        Assert.Equal(written.AddMinutes(-5), File.GetLastWriteTimeUtc(FilePath));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void WhatPackingLeavesOutIsSavedAndReadNextTime()
    {
        SettingsViewModel settings = Load(offered: true);
        Assert.Equal(PackExclusions.MacMetadata, settings.PackExclusions);

        settings.PackSkipsDsStore = false;

        Assert.Equal(new PackExclusions(DesktopServicesStore: false, AppleDouble: true), settings.PackExclusions);
        SettingsViewModel again = Load(offered: true);
        Assert.False(again.PackSkipsDsStore);
        Assert.True(again.PackSkipsAppleDouble);
    }

    [Fact]
    public void WherePackingIsNotOfferedNothingIsLeftOut()
    {
        SettingsViewModel settings = Load(offered: false);

        Assert.True(settings.PackSkipsDsStore);   // the choice is kept, but not applied
        Assert.Equal(PackExclusions.None, settings.PackExclusions);
    }

    [Fact]
    public void PackingIsOfferedOnMacOSOnly() =>
        Assert.Equal(OperatingSystem.IsMacOS(), Load().PackingOffered);

    private SettingsViewModel Load(bool offered)
    {
        var file = new SettingsFile(FilePath);
        return new SettingsViewModel(new Strings(CultureInfo.InvariantCulture), file, file.ReadOrDefaults()) { PackingOffered = offered };
    }

    private SettingsViewModel Load()
    {
        var file = new SettingsFile(FilePath);
        return new SettingsViewModel(new Strings(CultureInfo.InvariantCulture), file, file.ReadOrDefaults());
    }
}
