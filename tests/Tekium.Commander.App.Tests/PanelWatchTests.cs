using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;
using Xunit;

namespace Tekium.Commander.App.Tests;

/// <summary>A panel follows changes made outside the app to the folder it shows (docs/adr/0054).</summary>
public sealed class PanelWatchTests : IDisposable
{
    private static readonly VfsPath Here = Listings.Here;
    private static readonly VfsPath Beta = VfsPath.Local(Listings.Under("beta"));

    private readonly WatchedProvider _provider = new();
    private readonly PanelViewModel _panel;

    public PanelWatchTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog, Formats.Invariant())
        {
            WatchQuiet = TimeSpan.FromMilliseconds(20),
            WatchLongest = TimeSpan.FromMilliseconds(300),
        };
    }

    [Fact]
    public Task AFileDeletedOutsideLeavesThePanel() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt", "c.txt")));
        await _panel.LoadAsync(Here);
        Assert.True(_panel.IsWatching);

        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "c.txt")));
        await ChangeAndFollowAsync(Here);

        Assert.Equal(["..", "a.txt", "c.txt"], Names());
    });

    [Fact]
    public Task TheFirstPanelFollowsFromTheStartupLoad() => UiThread.Run(async () =>
    {
        // The early load starts its watch on the pool, before the window exists; a change may come before it is adopted.
        TaskCompletionSource<ListResult> early = _provider.Listings.AnswerLater();
        _panel.LoadEarly(Here);
        await _provider.Listings.WaitForRequestsAsync(1);
        _provider.Change(Here);
        early.SetResult(new Listed(Listings.With(Here, "a.txt")));
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt")));

        await _panel.LoadAsync(Here);
        await _provider.Listings.WaitForRequestsAsync(2);
        await WindowHarness.Until(() => _panel.Rows.Count == 3);

        Assert.Equal(["..", "a.txt", "b.txt"], Names());
        Assert.True(_panel.IsWatching);
    });

    [Fact]
    public Task ABurstIsListedOnce() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);

        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt")));
        await ChangeAndFollowAsync(Here, times: 500);
        await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);

        Assert.Equal(2, _provider.Listings.RequestCount);
    });

    [Fact]
    public Task ABurstThatNeverPausesIsStillListed() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);

        // Notices sent while the first listing starts reach its new watch, and may list once more.
        for (int i = 0; i < 4; i++)
        {
            _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt")));
        }

        // A notice every 5 ms, more often than the 20 ms pause: still listed once WatchLongest has passed.
        DateTime giveUp = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (Volatile.Read(ref _provider.Listings.RequestCount) < 2)
        {
            Assert.True(DateTime.UtcNow < giveUp, "A burst that never pauses was never listed.");
            _provider.Change(Here);
            await Task.Delay(TimeSpan.FromMilliseconds(5), TestContext.Current.CancellationToken);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        await _panel.Followed;
        Assert.Equal(["..", "a.txt", "b.txt"], Names());
    });

    [Fact]
    public Task CursorAndMarksStayOnTheirNames() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "b.txt", "c.txt", "d.txt")));
        await _panel.LoadAsync(Here);
        _panel.SelectedIndex = 1;   // b.txt
        _panel.ToggleMarkAndMove(1);   // marks b.txt, cursor to c.txt

        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt", "c.txt", "d.txt")));
        await ChangeAndFollowAsync(Here);

        Assert.Equal("c.txt", _panel.Rows[_panel.SelectedIndex].Name);
        Assert.Equal(1, _panel.MarkedCount);
        Assert.Equal([VfsPaths.Child(Here, "b.txt")], _panel.Selection());
    });

    [Fact]
    public Task TheFolderGoneOpensTheFolderAbove() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Beta, "a.txt")));
        await _panel.LoadAsync(Beta);

        _provider.Listings.Answer(new NotFound(Beta));
        _provider.Listings.Answer(new Listed(Listings.With(Here, "other/")));
        await ChangeAndFollowAsync(Beta);

        Assert.Equal(Here, _panel.Path);
        Assert.IsType<PanelReady>(_panel.State.Value);
        Assert.Equal([Here], _provider.Watched());
    });

    [Fact]
    public Task LeavingAFolderStopsFollowingIt() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "beta/")));
        await _panel.LoadAsync(Here);
        _provider.Listings.Answer(new Listed(Listings.With(Beta, "a.txt")));

        await _panel.LoadAsync(Beta);

        Assert.Equal([Beta], _provider.Watched());
    });

    [Fact]
    public Task ListingTheSameFolderAgainKeepsItsWatch() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));

        await _panel.ReloadAsync();

        Assert.Equal(1, _provider.Started);
        Assert.Equal([Here], _provider.Watched());
    });

    [Fact]
    public Task ATabOffScreenFollowsNothingUntilShown() => UiThread.Run(async () =>
    {
        _panel.IsCurrentTab = true;
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);

        _panel.IsCurrentTab = false;
        Assert.Empty(_provider.Watched());

        _panel.IsCurrentTab = true;
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.ShowTabAsync();
        Assert.Equal([Here], _provider.Watched());
    });

    [Fact]
    public Task ALocationBeingTypedIsKept() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);
        _panel.Location = Listings.Under("half-typ");

        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt")));
        await ChangeAndFollowAsync(Here);

        Assert.Equal(["..", "a.txt", "b.txt"], Names());
        Assert.Equal(Listings.Under("half-typ"), _panel.Location);
    });

    [Fact]
    public Task AFolderThatCannotBeWatchedIsStillShown() => UiThread.Run(async () =>
    {
        _provider.Refuse = new Denied(Here);
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));

        await _panel.LoadAsync(Here);

        Assert.IsType<PanelReady>(_panel.State.Value);
        Assert.False(_panel.IsWatching);
    });

    [Fact]
    public Task AFolderNotListedIsNotFollowed() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Denied(Here));

        await _panel.LoadAsync(Here);

        Assert.False(_panel.IsWatching);
        Assert.Empty(_provider.Watched());
    });

    [Fact]
    public Task ClosingThePanelStopsFollowing() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);

        _panel.Dispose();

        Assert.Empty(_provider.Watched());
    });

    [Fact]
    public Task AnOperationHoldsTheWatchAndItsListingStartsANewOne() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);

        _panel.HoldWatch = true;
        Assert.Empty(_provider.Watched());
        _provider.Change(Here);

        // As an operation ends: the hold goes, then the operation lists the panel again.
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt")));
        _panel.HoldWatch = false;
        await _panel.ReloadAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);

        Assert.Equal(2, _provider.Listings.RequestCount);
        Assert.Equal([Here], _provider.Watched());
    });

    [Fact]
    public Task AHoldEndedWithoutAListingListsOnceToFollowAgain() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);
        _panel.HoldWatch = true;

        // A test of archives, or a cancelled question: nothing lists the panel when the hold ends.
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt", "b.txt")));
        _panel.HoldWatch = false;
        await _provider.Listings.WaitForRequestsAsync(2);
        await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);

        Assert.Equal(["..", "a.txt", "b.txt"], Names());
        Assert.Equal([Here], _provider.Watched());
    });

    [Fact]
    public Task AFolderEnteredDuringAHoldIsFollowedWhenItEnds() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "beta/")));
        await _panel.LoadAsync(Here);
        _panel.HoldWatch = true;
        _provider.Listings.Answer(new Listed(Listings.With(Beta, "a.txt")));
        await _panel.LoadAsync(Beta);
        Assert.Empty(_provider.Watched());

        _provider.Listings.Answer(new Listed(Listings.With(Beta, "a.txt")));
        _panel.HoldWatch = false;
        await _provider.Listings.WaitForRequestsAsync(3);
        await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);

        Assert.Equal([Beta], _provider.Watched());
    });

    [Fact]
    public Task APanelThatCouldNotFollowListsNothingWhenAHoldEnds() => UiThread.Run(async () =>
    {
        _provider.Refuse = new Denied(Here);
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);

        _panel.HoldWatch = true;
        _panel.HoldWatch = false;
        await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);

        Assert.Equal(1, _provider.Listings.RequestCount);
    });

    [Fact]
    public Task EachListingAfterANoticeHasANewWatch() => UiThread.Run(async () =>
    {
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await _panel.LoadAsync(Here);

        // The notice may have been the end of the watch (the folder deleted and made again): the old one says nothing more.
        _provider.Listings.Answer(new Listed(Listings.With(Here, "a.txt")));
        await ChangeAndFollowAsync(Here);

        Assert.Equal(2, _provider.Started);
        Assert.Equal([Here], _provider.Watched());
    });

    public void Dispose() => _panel.Dispose();

    /// <summary>Plays the OS, then waits for the panel to list again.</summary>
    private async Task ChangeAndFollowAsync(VfsPath path, int times = 1)
    {
        int before = Volatile.Read(ref _provider.Listings.RequestCount);
        _provider.Change(path, times);
        await _provider.Listings.WaitForRequestsAsync(before + 1);
        await _panel.Followed;
    }

    private string[] Names()
    {
        var names = new string[_panel.Rows.Count];
        for (int i = 0; i < names.Length; i++)
        {
            FileRow row = _panel.Rows[i];
            names[i] = row.IsParent ? ".." : row.Name;
        }

        return names;
    }
}
