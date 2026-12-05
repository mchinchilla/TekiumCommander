using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>The window's place in settings.json (docs/adr/0045): a bad value costs the place, never the rest.</summary>
public sealed class WindowSettingsCodecTests
{
    [Fact]
    public void ByDefaultNoPlaceIsKept() => Assert.Null(AppSettings.Default.Window);

    [Theory]
    [InlineData(120, 80, 1280, 800, false)]
    [InlineData(-1800, 40, 1024.5, 700, true)]   // a screen left of the main one has negative coordinates
    public void WhatIsWrittenReadsBack(int x, int y, double width, double height, bool maximized)
    {
        AppSettings settings = AppSettings.Default with { Window = new WindowPlacement(x, y, width, height, maximized) };

        Assert.Equal(settings, Read(SettingsCodec.Write(settings)));
    }

    [Fact]
    public void TheFileIsReadableByAPerson()
    {
        string json = SettingsCodec.Write(AppSettings.Default with { Window = new WindowPlacement(10, 20, 900, 600, Maximized: true) });

        Assert.Contains("\"window\": {", json, StringComparison.Ordinal);
        Assert.Contains("\"x\": 10", json, StringComparison.Ordinal);
        Assert.Contains("\"maximized\": true", json, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPlaceWritesNoWindow() =>
        Assert.DoesNotContain("\"window\"", SettingsCodec.Write(AppSettings.Default), StringComparison.Ordinal);

    [Theory]
    [InlineData("\"window\": 3")]
    [InlineData("\"window\": {\"x\": 1, \"y\": 2, \"width\": 800}")]                                  // no height
    [InlineData("\"window\": {\"x\": \"1\", \"y\": 2, \"width\": 800, \"height\": 600}")]             // a string
    [InlineData("\"window\": {\"x\": 1.5, \"y\": 2, \"width\": 800, \"height\": 600}")]               // pixels are whole
    [InlineData("\"window\": {\"x\": 1, \"y\": 2, \"width\": 0, \"height\": 600}")]                   // no size
    [InlineData("\"window\": {\"x\": 1, \"y\": 2, \"width\": 800, \"height\": 1e9}")]                 // not a screen's
    [InlineData("\"window\": {\"x\": 99999999, \"y\": 2, \"width\": 800, \"height\": 600}")]          // nowhere
    public void APlaceOfTheWrongShapeCostsOnlyThePlace(string window)
    {
        AppSettings read = Read("{\"showHidden\": true, " + window + "}");

        Assert.Null(read.Window);
        Assert.True(read.ShowHidden);
    }

    [Fact]
    public void MaximizedThatIsNotABooleanIsNot()
    {
        AppSettings read = Read("{\"window\": {\"x\": 1, \"y\": 2, \"width\": 800, \"height\": 600, \"maximized\": \"yes\"}}");

        Assert.Equal(new WindowPlacement(1, 2, 800, 600, Maximized: false), read.Window);
    }

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}
