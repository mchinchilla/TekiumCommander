using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>Typing ahead in one panel, without the window: where the cursor lands and what the indicator says (docs/adr/0026).</summary>
public sealed class TypeAheadPanelTests : IDisposable
{
    private readonly ScriptedProvider _provider = new();
    private readonly ManualTime _time = new();
    private readonly PanelViewModel _panel;

    public TypeAheadPanelTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog, Formats.Invariant()) { Time = _time };
    }

    [Fact]
    public Task TypingJumpsToTheFirstNameStartingWithIt() => Loaded(["alpha/", "beta/", "bravo.txt", "charlie.txt"], () =>
    {
        Assert.True(_panel.TypeAhead("b"));
        Assert.Equal("beta", Cursor());

        _panel.TypeAhead("r");
        Assert.Equal("bravo.txt", Cursor());
        Assert.Equal("br", _panel.TypedText);
        Assert.False(_panel.TypedMissing);
    });

    [Fact]
    public Task TheSameLetterAgainGoesToTheNextOne() => Loaded(["beta/", "bravo.txt", "charlie.txt", "bus.txt"], () =>
    {
        _panel.TypeAhead("b");
        _panel.TypeAhead("b");
        Assert.Equal("bravo.txt", Cursor());

        _panel.TypeAhead("b");
        Assert.Equal("bus.txt", Cursor());

        _panel.TypeAhead("b");
        Assert.Equal("beta", Cursor());   // wraps around, never onto ".."
    });

    [Fact]
    public Task NoMatchLeavesTheCursorAndSaysSo() => Loaded(["alpha/", "beta/"], () =>
    {
        _panel.TypeAhead("b");
        _panel.TypeAhead("x");

        Assert.Equal("beta", Cursor());
        Assert.Equal("bx", _panel.TypedText);
        Assert.True(_panel.TypedMissing);
    });

    [Fact]
    public Task APauseStartsANewSearch() => Loaded(["alpha/", "beta/", "charlie.txt"], () =>
    {
        _panel.TypeAhead("b");
        _time.Advance(TimeSpan.FromSeconds(1));

        _panel.TypeAhead("c");

        Assert.Equal("charlie.txt", Cursor());
        Assert.Equal("c", _panel.TypedText);
    });

    [Fact]
    public Task TheIndicatorGoesAfterThePause() => Loaded(["alpha/"], () =>
    {
        _panel.TypeAhead("a");
        _time.Advance(TimeSpan.FromMilliseconds(500));
        _panel.ExpireTypeAhead();
        Assert.Equal("a", _panel.TypedText);

        _time.Advance(TimeSpan.FromMilliseconds(500));
        _panel.ExpireTypeAhead();

        Assert.Equal(string.Empty, _panel.TypedText);
        Assert.False(_panel.IsTypingAhead);
    });

    [Fact]
    public Task EveryKeyIsAnnouncedEvenWhenTheTextStaysTheSame() => Loaded(["beta/", "bravo.txt"], () =>
    {
        // The indicator's timer restarts on this: the same letter again keeps "b" but extends the search.
        int keys = 0;
        _panel.TypeAheadKey += (_, _) => keys++;

        _panel.TypeAhead("b");
        _panel.TypeAhead("b");
        _panel.TypeAhead("b");
        _panel.TypeAheadBackspace();
        _panel.TypeAhead("\u0001");

        Assert.Equal(4, keys);
    });

    [Fact]
    public Task BackspaceEditsTheSearchWhileItLasts() => Loaded(["beta/", "bravo.txt"], () =>
    {
        _panel.TypeAhead("br");
        Assert.Equal("bravo.txt", Cursor());

        Assert.True(_panel.TypeAheadBackspace());
        Assert.Equal("b", _panel.TypedText);
        Assert.Equal("beta", Cursor());

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_panel.TypeAheadBackspace());
        Assert.Equal(string.Empty, _panel.TypedText);
    });

    [Fact]
    public Task MovingTheCursorEndsTheSearch() => Loaded(["alpha/", "beta/"], () =>
    {
        _panel.TypeAhead("b");

        _panel.SelectedIndex = 1;

        Assert.False(_panel.IsTypingAhead);
        Assert.Equal(string.Empty, _panel.TypedText);
    });

    [Fact]
    public Task ControlCharactersAreNotTyped() => Loaded(["alpha/"], () =>
    {
        Assert.False(_panel.TypeAhead("\u0001"));
        Assert.Equal(string.Empty, _panel.TypedText);
    });

    public void Dispose() => _panel.Dispose();

    private Task Loaded(string[] names, Action test) => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, names)));
        await _panel.LoadAsync(Listings.Here);
        test();
    });

    private string Cursor() => _panel.Rows[_panel.SelectedIndex].Name;
}
