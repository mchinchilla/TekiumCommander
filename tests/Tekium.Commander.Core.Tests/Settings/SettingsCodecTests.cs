using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>Reading and writing settings.json (docs/adr/0028): a bad value costs that value, never the rest.</summary>
public sealed class SettingsCodecTests
{
    [Fact]
    public void TheDefaultsAreTodaysLook()
    {
        AppearanceSettings defaults = AppSettings.Default.Appearance;

        Assert.Equal(WindowMaterial.Solid, defaults.Material);
        Assert.Equal(CornerStyle.Rounded, defaults.Corners);
        Assert.Equal(RowDensity.Normal, defaults.Density);
    }

    [Theory]
    [InlineData(0, 0, 1)]   // solid, rounded, normal
    [InlineData(1, 1, 0)]   // translucent, square, compact
    [InlineData(2, 0, 2)]   // blurred, rounded, comfortable
    public void WhatIsWrittenReadsBack(int material, int corners, int density)
    {
        var settings = new AppSettings(new AppearanceSettings((WindowMaterial)material, (CornerStyle)corners, (RowDensity)density));

        Assert.Equal(settings, Read(SettingsCodec.Write(settings)));
    }

    [Fact]
    public void TheFileIsReadableByAPerson()
    {
        string json = SettingsCodec.Write(new AppSettings(new AppearanceSettings(WindowMaterial.Blurred, CornerStyle.Square, RowDensity.Compact)));

        Assert.Contains("\"material\": \"blurred\"", json, StringComparison.Ordinal);
        Assert.Contains("\"corners\": \"square\"", json, StringComparison.Ordinal);
        Assert.Contains("\"density\": \"compact\"", json, StringComparison.Ordinal);
        Assert.Contains("\"version\": 1", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingFieldTakesItsDefault()
    {
        AppSettings read = Read("""{ "version": 1, "appearance": { "corners": "square" } }""");

        Assert.Equal(new AppearanceSettings(WindowMaterial.Solid, CornerStyle.Square, RowDensity.Normal), read.Appearance);
    }

    [Fact]
    public void AnEmptyObjectIsTheDefaults() => Assert.Equal(AppSettings.Default, Read("{}"));

    [Fact]
    public void AnUnknownValueCostsOnlyThatField()
    {
        // A newer version's value, or a typo: the other choices stay.
        AppSettings read = Read("""{ "appearance": { "material": "glass", "corners": "square", "density": "comfortable" } }""");

        Assert.Equal(new AppearanceSettings(WindowMaterial.Solid, CornerStyle.Square, RowDensity.Comfortable), read.Appearance);
    }

    [Fact]
    public void ValuesAreMatchedWithoutCase()
    {
        AppSettings read = Read("""{ "appearance": { "material": "Blurred", "corners": "SQUARE" } }""");

        Assert.Equal(WindowMaterial.Blurred, read.Appearance.Material);
        Assert.Equal(CornerStyle.Square, read.Appearance.Corners);
    }

    [Fact]
    public void UnknownFieldsAndCommentsAreIgnored()
    {
        AppSettings read = Read("""
            {
              // edited by hand
              "version": 2,
              "future": { "x": 1 },
              "appearance": { "density": "compact", "accent": "pink" },
            }
            """);

        Assert.Equal(RowDensity.Compact, read.Appearance.Density);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{ "appearance": """)]
    [InlineData("""{ "appearance": { "material": 3 } }""")]
    [InlineData("[]")]
    [InlineData("null")]
    public void AFileThatIsNotSettingsIsMalformed(string json)
    {
        SettingsParseResult result = SettingsCodec.Parse(json);

        Assert.IsType<SettingsMalformed>(result.Value);
    }

    [Fact]
    public void ByDefaultTheLanguageFollowsTheSystemAndHiddenFilesAreHidden()
    {
        Assert.Null(AppSettings.Default.Language);
        Assert.False(AppSettings.Default.ShowHidden);
    }

    [Theory]
    [InlineData("es")]
    [InlineData("pt-BR")]
    [InlineData("zh-Hant-TW")]
    public void AChosenLanguageAndHiddenFilesReadBack(string language)
    {
        var settings = AppSettings.Default with { Language = language, ShowHidden = true };

        string json = SettingsCodec.Write(settings);

        Assert.Contains($"\"language\": \"{language}\"", json, StringComparison.Ordinal);
        Assert.Contains("\"showHidden\": true", json, StringComparison.Ordinal);
        Assert.Equal(settings, Read(json));
    }

    [Fact]
    public void FollowingTheSystemWritesNoLanguage() =>
        Assert.DoesNotContain("language", SettingsCodec.Write(AppSettings.Default), StringComparison.Ordinal);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("../../etc/passwd")]
    [InlineData("es_ES")]
    [InlineData("-es")]
    [InlineData("es-")]
    [InlineData("es--MX")]
    [InlineData("1es")]
    [InlineData("an-absurdly-long-language-tag-that-goes-on")]
    public void ALanguageThatIsNotATagFollowsTheSystemAndKeepsTheRest(string language)
    {
        AppSettings read = Read($$"""{ "language": "{{language}}", "showHidden": true }""");

        Assert.Null(read.Language);
        Assert.True(read.ShowHidden);
    }

    [Theory]
    [InlineData("\"yes\"")]
    [InlineData("1")]
    [InlineData("null")]
    public void HiddenFilesThatAreNotABooleanStayHiddenAndKeepTheRest(string value)
    {
        AppSettings read = Read($$"""{ "language": "es", "showHidden": {{value}} }""");

        Assert.False(read.ShowHidden);
        Assert.Equal("es", read.Language);
    }

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}
