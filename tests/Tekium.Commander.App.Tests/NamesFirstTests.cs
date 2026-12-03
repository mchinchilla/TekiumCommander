using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>Names-first navigation of large directories (docs/adr/0012): show names, then swap in the full listing.</summary>
public sealed class NamesFirstTests : IDisposable
{
    private const int Large = PanelViewModel.ProvisionalMinimum;
    private static readonly VfsPath Beta = VfsPath.Local(Listings.Under("beta"));

    private readonly ScriptedProvider _provider = new();
    private readonly PanelViewModel _panel;

    public NamesFirstTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog, Formats.Invariant());
    }

    [Fact]
    public Task LargeDirectoryShowsNamesFirstThenTheFullListing() => UiThread.Run(async () =>
    {
        DirectoryListing names = Listings.Names(Large);
        _provider.AnswerNames(new Listed(names));
        TaskCompletionSource<ListResult> full = _provider.AnswerLater();

        await _panel.LoadAsync(Listings.Here);

        Assert.True(_panel.LastLoad.Provisional);
        Assert.Equal(Large + 1, _panel.Rows.Count);
        Assert.Equal(string.Empty, _panel.Rows[2].SizeText);
        Assert.Equal(string.Empty, _panel.Rows[2].ModifiedText);

        full.SetResult(new Listed(Listings.Of(Large)));
        await _panel.Completed;

        Assert.Equal(Large + 1, _panel.Rows.Count);
        Assert.NotEqual(string.Empty, _panel.Rows[2].SizeText);
        Assert.True(Listings.IsDisposed(names));
        Assert.IsType<PanelReady>(_panel.State.Value);
    });

    [Fact]
    public Task SmallDirectoryGoesStraightToTheFullListing() => UiThread.Run(async () =>
    {
        DirectoryListing names = Listings.Names(5);
        _provider.AnswerNames(new Listed(names));
        _provider.Answer(new Listed(Listings.Of(5)));

        await _panel.LoadAsync(Listings.Here);

        Assert.False(_panel.LastLoad.Provisional);
        Assert.NotEqual(string.Empty, _panel.Rows[2].SizeText);
        Assert.True(Listings.IsDisposed(names));
        Assert.True(_panel.Completed.IsCompleted);
    });

    [Fact]
    public Task OrderThatNeedsMetadataGoesStraightToTheFullListing() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.Of(1)));
        await _panel.LoadAsync(Listings.Here);
        await _panel.SortByAsync(SortColumn.Size);

        _provider.AnswerNames(new Listed(Listings.Names(Large)));
        _provider.Answer(new Listed(Listings.Of(Large)));
        await _panel.LoadAsync(Listings.Here);

        Assert.False(_panel.LastLoad.Provisional);
        Assert.NotEqual(string.Empty, _panel.Rows[2].SizeText);
    });

    [Fact]
    public Task CursorStaysOnTheSameNameWhenTheFullListingArrives() => UiThread.Run(async () =>
    {
        _provider.AnswerNames(new Listed(Listings.Names(Large)));
        TaskCompletionSource<ListResult> full = _provider.AnswerLater();
        await _panel.LoadAsync(Listings.Here);
        _panel.SelectedIndex = 42;
        string name = _panel.Rows[42].Name;

        full.SetResult(new Listed(Listings.Of(Large)));
        await _panel.Completed;

        Assert.Equal(name, _panel.Rows[_panel.SelectedIndex].Name);
    });

    [Fact]
    public Task NavigatingAwayDropsTheFullListingThatArrivesLate() => UiThread.Run(async () =>
    {
        _provider.AnswerNames(new Listed(Listings.Names(Large)));
        TaskCompletionSource<ListResult> full = _provider.AnswerLater();
        await _panel.LoadAsync(Listings.Here);
        // The full listing is asked for from the pool: let it take its answer before scripting Beta's.
        await _provider.WaitForRequestsAsync(1);

        _provider.Answer(new Listed(Listings.With(Beta, "inner.txt")));
        await _panel.LoadAsync(Beta);
        DirectoryListing late = Listings.Of(Large);
        full.SetResult(new Listed(late));
        await _panel.Completed;
        await WaitUntilAsync(() => Listings.IsDisposed(late));

        Assert.Equal(Beta.Path, _panel.Location);
        Assert.Equal("inner.txt", _panel.Rows[1].Name);
    });

    [Fact]
    public Task FilterTypedDuringTheFirstLookAppliesToTheFullListing() => UiThread.Run(async () =>
    {
        _provider.AnswerNames(new Listed(Listings.Names(Large)));
        TaskCompletionSource<ListResult> full = _provider.AnswerLater();
        await _panel.LoadAsync(Listings.Here);
        _panel.FilterText = "file-000001.txt";
        await _panel.Settled;
        Assert.Equal(2, _panel.Rows.Count);

        full.SetResult(new Listed(Listings.Of(Large)));
        await _panel.Completed;
        await _panel.Settled;

        Assert.Equal(2, _panel.Rows.Count);
        Assert.Equal("file-000001.txt", _panel.Rows[1].Name);
        Assert.NotEqual(string.Empty, _panel.Rows[1].SizeText);
    });

    public void Dispose() => _panel.Dispose();

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int waited = 0; !condition(); waited++)
        {
            Assert.True(waited < 5000, "condition never held");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }
}
