using Tekium.Commander.App.Settings;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.App.Tests.Settings;

/// <summary>settings.json on disk (docs/adr/0028), in a temporary folder: never the user's data folder.</summary>
public sealed class SettingsFileTests : IDisposable
{
    private static readonly AppSettings Chosen = new(new AppearanceSettings(WindowMaterial.Blurred, CornerStyle.Square, RowDensity.Compact));

    private readonly string _directory = Directory.CreateTempSubdirectory("tekium-settings-").FullName;

    [Fact]
    public void NoFileYetIsMissing() => Assert.IsType<SettingsMissing>(File().Read().Value);

    [Fact]
    public void NoFolderYetIsMissingToo() =>
        Assert.IsType<SettingsMissing>(new SettingsFile(Path.Join(_directory, "absent", "settings.json")).Read().Value);

    [Fact]
    public void WhatIsSavedIsReadBack()
    {
        Assert.IsType<SettingsSaved>(File().Write(Chosen).Value);

        Assert.Equal(Chosen, Assert.IsType<AppSettings>(File().Read().Value));
    }

    [Fact]
    public void SavingCreatesTheFolderAndLeavesNoTemporary()
    {
        var file = new SettingsFile(Path.Join(_directory, "new", "settings.json"));

        Assert.IsType<SettingsSaved>(file.Write(Chosen).Value);

        Assert.Equal(["settings.json"], Directory.GetFiles(Path.Join(_directory, "new")).Select(Path.GetFileName));
    }

    [Fact]
    public void AMalformedFileIsKeptAsideWhenTheUserSavesAgain()
    {
        string path = Path.Join(_directory, "settings.json");
        System.IO.File.WriteAllText(path, "{ hand edited, broken");
        var file = new SettingsFile(path);

        Assert.IsType<SettingsMalformed>(file.Read().Value);
        Assert.IsType<SettingsSaved>(file.Write(Chosen).Value);

        Assert.Equal("{ hand edited, broken", System.IO.File.ReadAllText(path + ".bad"));
        Assert.Equal(Chosen, Assert.IsType<AppSettings>(file.Read().Value));
    }

    [Fact]
    public void AFolderWhereTheFileShouldBeIsUnreadable()
    {
        Directory.CreateDirectory(Path.Join(_directory, "settings.json"));

        Assert.IsType<SettingsUnreadable>(File().Read().Value);
        Assert.IsType<SettingsNotSaved>(File().Write(Chosen).Value);
    }

    [Fact]
    public void AReadOnlyFolderIsNotSaved()
    {
        if (OperatingSystem.IsWindows())
        {
            return;   // Unix permissions; Windows ACLs are another test
        }

        string locked = Directory.CreateDirectory(Path.Join(_directory, "locked")).FullName;
        System.IO.File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.IsType<SettingsNotSaved>(new SettingsFile(Path.Join(locked, "settings.json")).Write(Chosen).Value);
        }
        finally
        {
            System.IO.File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private SettingsFile File() => new(Path.Join(_directory, "settings.json"));
}
