using Tekium.Commander.Core.Packing;
using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>The packing part of settings.json (docs/adr/0047): macOS metadata stays out unless turned off.</summary>
public sealed class PackingSettingsCodecTests
{
    [Fact]
    public void ByDefaultBothAreLeftOut()
    {
        Assert.Equal(PackExclusions.MacMetadata, AppSettings.Default.Packing);
        Assert.Equal(AppSettings.Default, Read("""{ "version": 1 }"""));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void TheChoicesReadBack(bool store, bool appleDouble)
    {
        AppSettings settings = AppSettings.Default with { Packing = new PackExclusions(store, appleDouble) };

        Assert.Equal(settings, Read(SettingsCodec.Write(settings)));
    }

    [Fact]
    public void TheKeysAreTheDocumentedOnes()
    {
        string json = SettingsCodec.Write(AppSettings.Default with { Packing = new PackExclusions(DesktopServicesStore: false, AppleDouble: true) });

        Assert.Contains("\"skipDsStore\": false", json, StringComparison.Ordinal);
        Assert.Contains("\"skipAppleDouble\": true", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"no\"")]
    [InlineData("0")]
    [InlineData("null")]
    public void AValueThatIsNotABooleanKeepsTheDefault(string value) =>
        Assert.Equal(PackExclusions.MacMetadata, Read($$"""{ "packing": { "skipDsStore": {{value}}, "skipAppleDouble": {{value}} } }""").Packing);

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}
