using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>The updates part of settings.json (docs/adr/0032): on by default, and only an https feed is kept.</summary>
public sealed class UpdateSettingsCodecTests
{
    [Fact]
    public void ByDefaultUpdatesAreLookedForWithTheBuiltInFeed()
    {
        Assert.True(AppSettings.Default.CheckForUpdates);
        Assert.Null(AppSettings.Default.UpdateFeed);
        Assert.Equal(AppSettings.Default, Read("""{ "version": 1 }"""));
    }

    [Fact]
    public void TurningThemOffAndAFeedReadBack()
    {
        AppSettings settings = AppSettings.Default with { CheckForUpdates = false, UpdateFeed = "https://example.com/tekium" };

        string json = SettingsCodec.Write(settings);

        Assert.Equal(settings, Read(json));
        Assert.Contains("\"check\": false", json, StringComparison.Ordinal);
        Assert.Contains("\"feed\": \"https://example.com/tekium\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDefaultsWriteNoFeed() =>
        Assert.DoesNotContain("feed", SettingsCodec.Write(AppSettings.Default), StringComparison.Ordinal);

    [Theory]
    [InlineData("\"no\"")]
    [InlineData("0")]
    [InlineData("null")]
    public void ACheckThatIsNotABooleanStaysOn(string value) =>
        Assert.True(Read($$"""{ "updates": { "check": {{value}} } }""").CheckForUpdates);

    [Theory]
    [InlineData("http://example.com/tekium")]       // anyone on the way could hand over a package: nothing is signed
    [InlineData("file:///tmp/releases")]
    [InlineData("/tmp/releases")]
    [InlineData("example.com/tekium")]
    [InlineData("https://")]
    [InlineData("")]
    public void AFeedThatIsNotHttpsIsIgnored(string feed) =>
        Assert.Null(Read($$"""{ "updates": { "feed": "{{feed}}" } }""").UpdateFeed);

    [Theory]
    [InlineData("https://example.com/tekium")]
    [InlineData("HTTPS://downloads.example.com:8443/releases/")]
    public void AnHttpsFeedIsKept(string feed) =>
        Assert.Equal(feed, Read($$"""{ "updates": { "feed": "{{feed}}" } }""").UpdateFeed);

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}
