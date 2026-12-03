using Tekium.Commander.Core.Settings;
using Xunit;

namespace Tekium.Commander.Core.Tests.Settings;

/// <summary>The toolbar part of settings.json (docs/adr/0033): what shows, in a fixed order, and whether at all.</summary>
public sealed class ToolbarSettingsCodecTests
{
    [Fact]
    public void ByDefaultItIsHiddenWithEveryButtonAndTheirLabelsReady()
    {
        ToolbarSettings defaults = AppSettings.Default.Toolbar;

        Assert.False(defaults.Visible);   // shown, it cost ~9 ms of the first frame
        Assert.True(defaults.Labels);
        Assert.Equal(
            ToolbarButtons.Back | ToolbarButtons.Forward | ToolbarButtons.Up | ToolbarButtons.Refresh
                | ToolbarButtons.Copy | ToolbarButtons.Move | ToolbarButtons.NewFolder | ToolbarButtons.Delete | ToolbarButtons.Undo,
            defaults.Buttons);
        Assert.Equal(defaults, Read("{}").Toolbar);
    }

    [Fact]
    public void WhatIsWrittenReadsBack()
    {
        var toolbar = new ToolbarSettings(Visible: !ToolbarSettings.Default.Visible, Labels: false, ToolbarButtons.Copy | ToolbarButtons.Undo);

        string json = SettingsCodec.Write(AppSettings.Default with { Toolbar = toolbar });

        Assert.Equal(toolbar, Read(json).Toolbar);
        Assert.Contains("\"buttons\": [", json, StringComparison.Ordinal);
        Assert.Contains("\"copy\"", json, StringComparison.Ordinal);
        Assert.Contains("\"undo\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"move\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheButtonsAreWrittenInTheirFixedOrder()
    {
        string json = SettingsCodec.Write(AppSettings.Default);

        int back = json.IndexOf("\"back\"", StringComparison.Ordinal);
        int newFolder = json.IndexOf("\"newFolder\"", StringComparison.Ordinal);
        int undo = json.IndexOf("\"undo\"", StringComparison.Ordinal);
        Assert.True(back >= 0 && back < newFolder && newFolder < undo);
    }

    [Fact]
    public void UnknownNamesAreSkippedAndTheRestKept()
    {
        // A newer version's button, a typo, a number: only that entry goes.
        ToolbarSettings read = Read("""{ "toolbar": { "buttons": ["copy", "teleport", 3, "DELETE", null] } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.Delete, read.Buttons);
    }

    [Fact]
    public void AnEmptyListShowsNoButtons() =>
        Assert.Equal(ToolbarButtons.None, Read("""{ "toolbar": { "buttons": [] } }""").Toolbar.Buttons);

    [Fact]
    public void ButtonsThatAreNotAListTakeTheDefault() =>
        Assert.Equal(ToolbarSettings.Default.Buttons, Read("""{ "toolbar": { "buttons": "copy" } }""").Toolbar.Buttons);

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void VisibleAndLabelsAreRead(string value, bool expected)
    {
        ToolbarSettings read = Read($$"""{ "toolbar": { "visible": {{value}}, "labels": {{value}} } }""").Toolbar;

        Assert.Equal(expected, read.Visible);
        Assert.Equal(expected, read.Labels);
    }

    [Fact]
    public void AVisibleThatIsNotABooleanTakesTheDefault() =>
        Assert.Equal(ToolbarSettings.Default.Visible, Read("""{ "toolbar": { "visible": "yes" } }""").Toolbar.Visible);

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}
