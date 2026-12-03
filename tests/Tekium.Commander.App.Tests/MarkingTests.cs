using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>Marking rows for an operation, and reloading a panel after one (docs/adr/0014).</summary>
public sealed class MarkingTests : IDisposable
{
    private readonly ScriptedProvider _provider = new();
    private readonly PanelViewModel _panel;

    public MarkingTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog, Formats.Invariant());
    }

    [Fact]
    public Task MarkingMovesTheCursorAndTheSelectionFollowsTheViewOrder() => UiThread.Run(async () =>
    {
        await ShowAsync("d/", "a.txt", "b.txt", "c.txt");   // rows: .., d, a.txt, b.txt, c.txt

        _panel.SelectedIndex = 4;
        _panel.ToggleMarkAndMove(1);   // c.txt; already the last row
        _panel.SelectedIndex = 1;
        _panel.ToggleMarkAndMove(1);   // d
        _panel.ToggleMarkAndMove(1);   // a.txt

        Assert.Equal(3, _panel.SelectedIndex);
        Assert.Equal(3, _panel.MarkedCount);
        Assert.True(_panel.Rows[1].IsMarked);
        Assert.False(_panel.Rows[3].IsMarked);
        Assert.Equal([Listings.Under("d"), Listings.Under("a.txt"), Listings.Under("c.txt")], Paths(_panel.Selection()));
    });

    [Fact]
    public Task MarkingAgainUnmarks() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt");
        _panel.SelectedIndex = 1;

        _panel.ToggleMarkAndMove(0);
        _panel.ToggleMarkAndMove(0);

        Assert.Equal(0, _panel.MarkedCount);
        Assert.False(_panel.Rows[1].IsMarked);
    });

    [Fact]
    public Task WithoutMarksTheSelectionIsTheCursorRowAndNeverTheParent() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt", "b.txt");

        _panel.SelectedIndex = 2;
        Assert.Equal([Listings.Under("b.txt")], Paths(_panel.Selection()));

        _panel.SelectedIndex = 0;
        _panel.ToggleMarkAndMove(0);
        Assert.Equal(0, _panel.MarkedCount);
        Assert.Empty(_panel.Selection());
    });

    [Fact]
    public Task AMarkTheFilterHidesIsDropped() => UiThread.Run(async () =>
    {
        await ShowAsync("a.cs", "b.txt");
        _panel.SelectedIndex = 1;
        _panel.ToggleMarkAndMove(1);   // a.cs
        _panel.ToggleMarkAndMove(1);   // b.txt

        _panel.FilterText = "*.cs";
        await _panel.Settled;
        _panel.FilterText = string.Empty;
        await _panel.Settled;

        Assert.Equal([Listings.Under("a.cs")], Paths(_panel.Selection()));
        Assert.False(_panel.Rows[_panel.Rows.IndexOfName("b.txt")].IsMarked);
    });

    [Fact]
    public Task NavigatingAwayClearsTheMarks() => UiThread.Run(async () =>
    {
        await ShowAsync("d/", "a.txt");
        _panel.SelectedIndex = 2;
        _panel.ToggleMarkAndMove(0);

        _provider.Answer(new Listed(Listings.With(VfsPath.Local(Listings.Under("d")), "x.txt")));
        await _panel.LoadAsync(VfsPath.Local(Listings.Under("d")));

        Assert.Equal(0, _panel.MarkedCount);
    });

    [Fact]
    public Task ReloadKeepsTheMarksStillThereAndTheCursorPosition() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt", "b.txt", "c.txt");
        _panel.SelectedIndex = 1;
        _panel.ToggleMarkAndMove(1);   // a.txt marked; cursor on b.txt
        _panel.ToggleMarkAndMove(0);   // b.txt marked too

        // An operation moved b.txt away; a new file sorts first.
        _provider.Answer(new Listed(Listings.With(Listings.Here, "0-new.txt", "a.txt", "c.txt")));
        await _panel.ReloadAsync();

        Assert.Equal([Listings.Under("a.txt")], Paths(_panel.Selection()));   // b.txt's mark went with it
        Assert.Equal(2, _panel.SelectedIndex);                       // its name is gone: same position
        Assert.Equal("a.txt", _panel.Rows[2].Name);
    });

    [Fact]
    public Task ReloadKeepsTheCursorOnTheSameName() => UiThread.Run(async () =>
    {
        await ShowAsync("b.txt", "c.txt");
        _panel.SelectedIndex = 2;   // c.txt

        _provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt", "b.txt", "c.txt")));
        await _panel.ReloadAsync();

        Assert.Equal("c.txt", _panel.Rows[_panel.SelectedIndex].Name);
    });

    [Fact]
    public Task ReloadCanLandOnANamedEntry() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt");

        _provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt", "new folder/")));
        await _panel.ReloadAsync(focus: "new folder");

        Assert.Equal("new folder", _panel.Rows[_panel.SelectedIndex].Name);
    });

    [Fact]
    public Task ReloadDoesNotRecordHistory() => UiThread.Run(async () =>
    {
        await ShowAsync("a.txt");
        _provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt")));
        await _panel.ReloadAsync();

        Assert.False(_panel.BackCommand.CanExecute(null) && await BackChangesLocationAsync());
    });

    public void Dispose() => _panel.Dispose();

    private async Task<bool> BackChangesLocationAsync()
    {
        string before = _panel.Location;
        await _panel.BackAsync();
        return _panel.Location != before;
    }

    private async Task ShowAsync(params string[] names)
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        await _panel.LoadAsync(Listings.Here);
    }

    private static string[] Paths(IReadOnlyList<VfsPath> paths) => [.. paths.Select(p => p.Path)];
}
