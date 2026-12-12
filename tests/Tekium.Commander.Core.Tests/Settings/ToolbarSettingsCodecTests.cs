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
                | ToolbarButtons.Copy | ToolbarButtons.Move | ToolbarButtons.NewFolder | ToolbarButtons.Delete
                | ToolbarButtons.Pack | ToolbarButtons.Unpack | ToolbarButtons.TestArchives | ToolbarButtons.Undo
                | ToolbarButtons.Connections | ToolbarButtons.Rename | ToolbarButtons.Search | ToolbarButtons.CompareContent,
            defaults.Buttons);
        Assert.Equal(defaults, Read("{}").Toolbar);
    }

    [Fact]
    public void WhatIsWrittenReadsBack()
    {
        var toolbar = new ToolbarSettings(Visible: !ToolbarSettings.Default.Visible, Labels: false, ToolbarButtons.Copy | ToolbarButtons.Undo);

        string json = SettingsCodec.Write(AppSettings.Default with { Toolbar = toolbar });

        Assert.Equal(toolbar, Read(json).Toolbar);
        int start = json.IndexOf("\"buttons\": [", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string buttons = json[start..json.IndexOf(']', start, StringComparison.Ordinal)];
        Assert.Contains("\"copy\"", buttons, StringComparison.Ordinal);
        Assert.Contains("\"undo\"", buttons, StringComparison.Ordinal);
        Assert.DoesNotContain("\"move\"", buttons, StringComparison.Ordinal);
    }

    [Fact]
    public void TheButtonsAreWrittenInTheirFixedOrder()
    {
        string json = SettingsCodec.Write(AppSettings.Default);

        int back = json.IndexOf("\"back\"", StringComparison.Ordinal);
        int newFolder = json.IndexOf("\"newFolder\"", StringComparison.Ordinal);
        int pack = json.IndexOf("\"pack\"", StringComparison.Ordinal);
        int test = json.IndexOf("\"testArchives\"", StringComparison.Ordinal);
        int undo = json.IndexOf("\"undo\"", StringComparison.Ordinal);
        Assert.True(back >= 0 && back < newFolder && newFolder < pack && pack < test && test < undo);
    }

    [Fact]
    public void AListWrittenBeforeTheArchiveButtonsGainsThem()
    {
        // settings.json from before docs/adr/0044: no "offered", so the list chose among the first nine only.
        ToolbarSettings read = Read("""{ "toolbar": { "buttons": ["copy", "undo"] } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.Pack | ToolbarButtons.Unpack | ToolbarButtons.TestArchives | ToolbarButtons.Undo | ToolbarButtons.Connections | ToolbarButtons.Rename | ToolbarButtons.Search | ToolbarButtons.CompareContent, read.Buttons);
    }

    [Fact]
    public void AButtonTurnedOffAfterItWasOfferedStaysOff()
    {
        var toolbar = new ToolbarSettings(Visible: true, Labels: true, ToolbarButtons.Copy | ToolbarButtons.Unpack);

        string json = SettingsCodec.Write(AppSettings.Default with { Toolbar = toolbar });

        Assert.Contains("\"offered\": [", json, StringComparison.Ordinal);
        Assert.Equal(toolbar, Read(json).Toolbar);
    }

    [Fact]
    public void OnlyTheButtonsNotYetOfferedAreAdded()
    {
        // A version that offered pack but not the other two: pack stays off, unpack and test arrive.
        const string offered = """["back", "forward", "up", "refresh", "copy", "move", "newFolder", "delete", "pack", "undo"]""";
        ToolbarSettings read = Read($$"""{ "toolbar": { "buttons": ["copy"], "offered": {{offered}} } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.Unpack | ToolbarButtons.TestArchives | ToolbarButtons.Connections | ToolbarButtons.Rename | ToolbarButtons.Search | ToolbarButtons.CompareContent, read.Buttons);
    }

    [Fact]
    public void AListWrittenBeforeTheConnectionsButtonGainsIt()
    {
        // settings.json from before docs/adr/0052: it offered the twelve, and the user had turned some off.
        const string offered = """["back", "forward", "up", "refresh", "copy", "move", "newFolder", "delete", "pack", "unpack", "testArchives", "undo"]""";
        ToolbarSettings read = Read($$"""{ "toolbar": { "visible": true, "buttons": ["copy", "move"], "offered": {{offered}} } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.Move | ToolbarButtons.Connections | ToolbarButtons.Rename | ToolbarButtons.Search | ToolbarButtons.CompareContent, read.Buttons);
    }

    [Fact]
    public void AListWrittenBeforeTheRenameButtonGainsIt()
    {
        // settings.json from before docs/adr/0053: it offered the thirteen, and the user had turned some off.
        const string offered = """["back", "forward", "up", "refresh", "copy", "move", "newFolder", "delete", "pack", "unpack", "testArchives", "undo", "connections"]""";
        ToolbarSettings read = Read($$"""{ "toolbar": { "visible": true, "buttons": ["copy", "move"], "offered": {{offered}} } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.Move | ToolbarButtons.Rename | ToolbarButtons.Search | ToolbarButtons.CompareContent, read.Buttons);
    }

    [Fact]
    public void AListWrittenBeforeTheSearchButtonGainsIt()
    {
        // settings.json from before the toolbar offered Find files (docs/adr/0059): it offered the fourteen.
        const string offered = """["back", "forward", "up", "refresh", "copy", "move", "newFolder", "delete", "pack", "unpack", "testArchives", "undo", "connections", "rename"]""";
        ToolbarSettings read = Read($$"""{ "toolbar": { "visible": true, "buttons": ["copy", "move"], "offered": {{offered}} } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.Move | ToolbarButtons.Search | ToolbarButtons.CompareContent, read.Buttons);
    }

    [Fact]
    public void AListWrittenBeforeTheCompareButtonGainsIt()
    {
        // settings.json from before docs/adr/0062: it offered the fifteen.
        const string offered = """["back", "forward", "up", "refresh", "copy", "move", "newFolder", "delete", "pack", "unpack", "testArchives", "undo", "connections", "rename", "search"]""";
        ToolbarSettings read = Read($$"""{ "toolbar": { "visible": true, "buttons": ["copy"], "offered": {{offered}} } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.CompareContent, read.Buttons);
    }

    [Fact]
    public void TheCompareButtonIsWrittenByName()
    {
        var toolbar = new ToolbarSettings(Visible: true, Labels: true, ToolbarButtons.CompareContent);

        string json = SettingsCodec.Write(AppSettings.Default with { Toolbar = toolbar });

        Assert.Contains("\"compareContent\"", json, StringComparison.Ordinal);
        Assert.Equal(toolbar, Read(json).Toolbar);
    }

    [Fact]
    public void TheSearchButtonIsWrittenByName()
    {
        var toolbar = new ToolbarSettings(Visible: true, Labels: true, ToolbarButtons.Search);

        string json = SettingsCodec.Write(AppSettings.Default with { Toolbar = toolbar });

        Assert.Contains("\"search\"", json, StringComparison.Ordinal);
        Assert.Equal(toolbar, Read(json).Toolbar);
    }

    [Fact]
    public void UnknownNamesAreSkippedAndTheRestKept()
    {
        // A newer version's button, a typo, a number: only that entry goes.
        ToolbarSettings read = Read($$"""{ "toolbar": { "buttons": ["copy", "teleport", 3, "DELETE", null], "offered": {{Offered}} } }""").Toolbar;

        Assert.Equal(ToolbarButtons.Copy | ToolbarButtons.Delete, read.Buttons);
    }

    [Fact]
    public void AnEmptyListShowsNoButtons() =>
        Assert.Equal(ToolbarButtons.None, Read($$"""{ "toolbar": { "buttons": [], "offered": {{Offered}} } }""").Toolbar.Buttons);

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

    /// <summary>Every button this version has, as it writes them: nothing is newer than the list.</summary>
    private const string Offered =
        """["back", "forward", "up", "refresh", "copy", "move", "newFolder", "delete", "pack", "unpack", "testArchives", "undo", "connections", "rename", "search", "compareContent"]""";

    private static AppSettings Read(string json) => Assert.IsType<AppSettings>(SettingsCodec.Parse(json).Value);
}
