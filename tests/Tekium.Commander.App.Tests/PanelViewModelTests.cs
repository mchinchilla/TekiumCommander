using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Abstractions.Modules;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.App.Tests;

public sealed class PanelViewModelTests : IDisposable
{
    private readonly ScriptedProvider _provider = new();
    private readonly PanelViewModel _panel;

    public PanelViewModelTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog);
    }

    [Fact]
    public async Task ListedShowsEveryEntry()
    {
        _provider.Answer(new Listed(Listings.Of(3)));

        await _panel.LoadAsync(Listings.Here);

        Assert.Equal(PanelStatus.Ready, _panel.Status);
        Assert.Equal(3, _panel.Rows.Count);
        Assert.Equal("file-000001.txt", _panel.Rows[1].Name);
        Assert.Equal("/here", _panel.Location);
        Assert.False(_panel.HasProblem);
    }

    [Fact]
    public async Task IncompleteShowsWhatWasReadAndTheCode()
    {
        _provider.Answer(new Incomplete(Listings.Of(2), 5));

        await _panel.LoadAsync(Listings.Here);

        Assert.Equal(PanelStatus.Partial, _panel.Status);
        Assert.Equal(2, _panel.Rows.Count);
        Assert.Equal(5, _panel.ErrorCode);
        Assert.True(_panel.HasProblem);
    }

    public static TheoryData<string> Errors => ["notfound", "notdir", "denied", "failed"];

    [Theory]
    [MemberData(nameof(Errors))]
    public async Task ErrorsEmptyThePanel(string kind)
    {
        ListResult result = kind switch
        {
            "notfound" => new NotFound(Listings.Here),
            "notdir" => new NotADirectory(Listings.Here),
            "denied" => new Denied(Listings.Here),
            _ => new Failed(Listings.Here, 77),
        };
        _provider.Answer(new Listed(Listings.Of(1)));
        await _panel.LoadAsync(Listings.Here);
        _provider.Answer(result);

        await _panel.LoadAsync(Listings.Here);

        Assert.Equal(PanelStatus.Error, _panel.Status);
        Assert.Empty(_panel.Rows);
        Assert.Equal(kind == "failed" ? 77 : 0, _panel.ErrorCode);
    }

    [Fact]
    public async Task UnknownSchemeIsAnError()
    {
        await _panel.LoadAsync(new VfsPath("sftp", "/x"));

        Assert.Equal(PanelStatus.Error, _panel.Status);
    }

    [Fact]
    public async Task NewListingDisposesThePreviousOne()
    {
        DirectoryListing first = Listings.Of(1);
        _provider.Answer(new Listed(first));
        await _panel.LoadAsync(Listings.Here);
        _provider.Answer(new Listed(Listings.Of(2)));

        await _panel.LoadAsync(Listings.Here);

        Assert.True(Listings.IsDisposed(first));
        Assert.Equal(2, _panel.Rows.Count);
    }

    [Fact]
    public async Task SupersededListingIsDroppedAndDisposed()
    {
        TaskCompletionSource<ListResult> slow = _provider.AnswerLater();
        Task firstLoad = _panel.LoadAsync(Listings.Here);
        _provider.Answer(new Listed(Listings.Of(2)));
        await _panel.LoadAsync(Listings.Here);

        DirectoryListing late = Listings.Of(5);
        slow.SetResult(new Listed(late));
        await firstLoad;

        Assert.Equal(2, _panel.Rows.Count);
        Assert.True(Listings.IsDisposed(late));
    }

    [Fact]
    public async Task DisposeReleasesTheListing()
    {
        DirectoryListing listing = Listings.Of(1);
        _provider.Answer(new Listed(listing));
        await _panel.LoadAsync(Listings.Here);

        _panel.Dispose();

        Assert.True(Listings.IsDisposed(listing));
        Assert.Empty(_panel.Rows);
    }

    public void Dispose() => _panel.Dispose();

    private sealed class SingleProviderModule(ScriptedProvider provider) : ITekiumModule
    {
        public string Id => "test";

        public void Register(IModuleRegistry registry) => registry.AddFileSystem(provider);
    }
}
