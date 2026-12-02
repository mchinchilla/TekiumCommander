using System.Globalization;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.App.Panels;
using Tekium.Commander.App.Tests.Localization;
using Tekium.Commander.App.ViewModels;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.App.Tests;

public sealed class PanelViewModelTests : IDisposable
{
    private static readonly VfsPath Beta = VfsPath.Local("/here/beta");

    private readonly ScriptedProvider _provider = new();
    private readonly RowFormat _format = Formats.Invariant();
    private readonly PanelViewModel _panel;

    public PanelViewModelTests()
    {
        var catalog = new ModuleCatalog();
        catalog.Load(new SingleProviderModule(_provider));
        _panel = new PanelViewModel(catalog, _format);
    }

    [Fact]
    public Task ListedShowsParentRowThenEntries() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.Of(3)));

        await _panel.LoadAsync(Listings.Here);

        Assert.IsType<PanelReady>(_panel.State.Value);
        Assert.Equal(4, _panel.Rows.Count);
        Assert.True(_panel.Rows[0].IsParent);
        Assert.Equal("file-000001.txt", _panel.Rows[2].Name);
        Assert.Equal("/here", _panel.Location);
        Assert.Equal(0, _panel.SelectedIndex);
        Assert.False(_panel.HasProblem);
        Assert.Equal("0 folders, 3 files", _panel.Summary);
    });

    [Fact]
    public Task LoadAdoptsTheEarlyLoadOfTheSamePath() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.Of(3)));

        _panel.LoadEarly(Listings.Here);
        await _panel.LoadAsync(Listings.Here);

        Assert.Equal([Listings.Here], _provider.Requests);
        Assert.Equal(4, _panel.Rows.Count);
        Assert.IsType<PanelReady>(_panel.State.Value);
    });

    [Fact]
    public Task LoadOfAnotherPathDiscardsTheEarlyLoad() => UiThread.Run(async () =>
    {
        // The early job runs on the pool: hold its answer until the second load has asked, so the order is fixed.
        TaskCompletionSource<ListResult> early = _provider.AnswerLater();
        _panel.LoadEarly(Listings.Here);
        await _provider.WaitForRequestsAsync(1);
        _provider.Answer(new Listed(Listings.Of(1)));

        Task load = _panel.LoadAsync(Beta);
        early.SetResult(new Listed(Listings.Of(3)));
        await load;

        Assert.Equal([Listings.Here, Beta], _provider.Requests);
        Assert.Equal("/here/beta", _panel.Location);
        Assert.Equal(2, _panel.Rows.Count);
    });

    [Fact]
    public Task RootHasNoParentRow() => UiThread.Run(async () =>
    {
        VfsPath root = VfsPath.Local(OperatingSystem.IsWindows() ? @"C:\" : "/");
        _provider.Answer(new Listed(Listings.Of(2)));

        await _panel.LoadAsync(root);

        Assert.Equal(2, _panel.Rows.Count);
        Assert.False(_panel.Rows[0].IsParent);
    });

    [Fact]
    public Task IncompleteShowsWhatWasReadAndSaysSo() => UiThread.Run(async () =>
    {
        _provider.Answer(new Incomplete(Listings.Of(2), 5));

        await _panel.LoadAsync(Listings.Here);

        Assert.Equal(new PanelPartial(5), Assert.IsType<PanelPartial>(_panel.State.Value));
        Assert.Equal(3, _panel.Rows.Count);
        Assert.Equal(_panel.Strings.PanelErrorIncomplete(5), _panel.Message);
        Assert.True(_panel.HasProblem);
    });

    public static TheoryData<string> Errors => ["notfound", "notdir", "denied", "damaged", "encrypted", "unsupported", "failed"];

    [Theory]
    [MemberData(nameof(Errors))]
    public Task EachErrorHasItsOwnMessageAndEmptiesThePanel(string kind) => UiThread.Run(async () =>
    {
        ListResult result = kind switch
        {
            "notfound" => new NotFound(Listings.Here),
            "notdir" => new NotADirectory(Listings.Here),
            "denied" => new Denied(Listings.Here),
            "damaged" => new Unreadable(Listings.Here, UnreadableReason.Damaged),
            "encrypted" => new Unreadable(Listings.Here, UnreadableReason.Encrypted),
            "unsupported" => new Unreadable(Listings.Here, UnreadableReason.Unsupported),
            _ => new Failed(Listings.Here, 77),
        };
        string expected = kind switch
        {
            "notfound" => _panel.Strings.PanelErrorNotFound,
            "notdir" => _panel.Strings.PanelErrorNotADirectory,
            "denied" => _panel.Strings.PanelErrorDenied,
            "damaged" => _panel.Strings.PanelErrorUnreadableDamaged,
            "encrypted" => _panel.Strings.PanelErrorUnreadableEncrypted,
            "unsupported" => _panel.Strings.PanelErrorUnreadableUnsupported,
            _ => _panel.Strings.PanelErrorFailed(77),
        };
        _provider.Answer(new Listed(Listings.Of(1)));
        await _panel.LoadAsync(Listings.Here);
        _provider.Answer(result);

        await _panel.LoadAsync(Listings.Here);

        Assert.Equal(expected, _panel.Message);
        Assert.Empty(_panel.Rows);
        Assert.Equal(string.Empty, _panel.Summary);
    });

    [Fact]
    public Task UnknownSchemeNamesTheScheme() => UiThread.Run(async () =>
    {
        await _panel.LoadAsync(new VfsPath("sftp", "/x"));

        Assert.IsType<PanelNoProvider>(_panel.State.Value);
        Assert.Contains("sftp", _panel.Message, StringComparison.Ordinal);
    });

    [Fact]
    public Task EnterOpensAFolderAndBackspaceReturnsWithTheCursorOnIt() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, "alpha/", "beta/", "gamma/", "z.txt")));
        await _panel.LoadAsync(Listings.Here);
        _panel.SelectedIndex = _panel.Rows.IndexOfName("beta");

        _provider.Answer(new Listed(Listings.With(Beta, "inner.txt")));
        await _panel.OpenSelectedAsync();
        Assert.Equal(Beta.Path, _panel.Location);

        _provider.Answer(new Listed(Listings.With(Listings.Here, "alpha/", "beta/", "gamma/", "z.txt")));
        await _panel.UpAsync();

        Assert.Equal([Listings.Here, Beta, Listings.Here], _provider.Requests);
        Assert.Equal("beta", _panel.Rows[_panel.SelectedIndex].Name);
    });

    [Fact]
    public Task EnterOnParentRowGoesUp() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.With(Beta, "inner.txt")));
        await _panel.LoadAsync(Beta);
        _panel.SelectedIndex = 0;

        _provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        await _panel.OpenSelectedAsync();

        Assert.Equal(Listings.Here.Path, _panel.Location);
        Assert.Equal("beta", _panel.Rows[_panel.SelectedIndex].Name);
    });

    [Fact]
    public Task BackAndForwardWalkTheHistory() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        await _panel.LoadAsync(Listings.Here);
        _provider.Answer(new Listed(Listings.With(Beta, "inner.txt")));
        await _panel.LoadAsync(Beta);

        _provider.Answer(new Listed(Listings.With(Listings.Here, "beta/")));
        await _panel.BackAsync();
        Assert.Equal(Listings.Here.Path, _panel.Location);

        _provider.Answer(new Listed(Listings.With(Beta, "inner.txt")));
        await _panel.ForwardAsync();
        Assert.Equal(Beta.Path, _panel.Location);

        await _panel.ForwardAsync();
        Assert.Equal(4, _provider.Requests.Count);
    });

    [Fact]
    public Task SameHeaderTwiceFlipsTheDirection() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, "small.txt", "large.txt", "dir/")));
        await _panel.LoadAsync(Listings.Here);

        await _panel.SortBySizeAsync();
        Assert.True(_panel.SizeHeader.IsAscending);
        Assert.False(_panel.NameHeader.IsAscending);
        Assert.Equal(["..", "dir", "small.txt", "large.txt"], Names());

        await _panel.SortBySizeAsync();
        Assert.True(_panel.SizeHeader.IsDescending);
        Assert.Equal(["..", "dir", "large.txt", "small.txt"], Names());
    });

    [Fact]
    public Task ResortKeepsTheCursorOnTheSameEntry() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, "a.txt", "b.txt", "c.txt")));
        await _panel.LoadAsync(Listings.Here);
        _panel.SelectedIndex = _panel.Rows.IndexOfName("a.txt");

        await _panel.SortByNameAsync();

        Assert.Equal("a.txt", _panel.Rows[_panel.SelectedIndex].Name);
        Assert.Equal(_panel.Rows.Count - 1, _panel.SelectedIndex);
    });

    [Fact]
    public Task FilterAndHiddenToggleApplyToFilesOnly() => UiThread.Run(async () =>
    {
        _provider.Answer(new Listed(Listings.With(Listings.Here, "src/", ".git/", "a.cs", "b.md", ".env")));
        await _panel.LoadAsync(Listings.Here);
        Assert.Equal(["..", "src", "a.cs", "b.md"], Names());

        _panel.FilterText = "*.cs";
        await _panel.Settled;
        Assert.Equal(["..", "src", "a.cs"], Names());

        _panel.FilterText = string.Empty;
        _panel.ShowHidden = true;
        await _panel.Settled;
        Assert.Equal(["..", ".git", "src", ".env", "a.cs", "b.md"], Names());
    });

    [Fact]
    public Task LanguageSwitchRelabelsWithoutReloading() => UiThread.Run(async () =>
    {
        _provider.Answer(new NotFound(Listings.Here));
        await _panel.LoadAsync(Listings.Here);
        string english = _panel.Message!;
        var changed = new List<string?>();
        _panel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        CultureInfo spanish = CultureInfo.GetCultureInfo("es");
        _panel.Strings.Use(spanish, RepositoryCatalogs.Open().Load(spanish));

        Assert.NotEqual(english, _panel.Message);
        Assert.Equal("Esta carpeta no existe.", _panel.Message);
        Assert.Contains(nameof(PanelViewModel.Message), changed);
        Assert.Single(_provider.Requests);
    });

    [Fact]
    public Task NewListingDisposesThePreviousOne() => UiThread.Run(async () =>
    {
        DirectoryListing first = Listings.Of(1);
        _provider.Answer(new Listed(first));
        await _panel.LoadAsync(Listings.Here);
        _provider.Answer(new Listed(Listings.Of(2)));

        await _panel.LoadAsync(Listings.Here);

        Assert.True(Listings.IsDisposed(first));
        Assert.Equal(3, _panel.Rows.Count);
    });

    [Fact]
    public Task SupersededListingIsDroppedAndDisposed() => UiThread.Run(async () =>
    {
        TaskCompletionSource<ListResult> slow = _provider.AnswerLater();
        Task firstLoad = _panel.LoadAsync(Listings.Here);
        await _provider.WaitForRequestsAsync(1);
        _provider.Answer(new Listed(Listings.Of(2)));
        await _panel.LoadAsync(Listings.Here);

        DirectoryListing late = Listings.Of(5);
        slow.SetResult(new Listed(late));
        await firstLoad;

        Assert.Equal(3, _panel.Rows.Count);
        Assert.True(Listings.IsDisposed(late));
    });

    [Fact]
    public Task DisposeReleasesTheListing() => UiThread.Run(async () =>
    {
        DirectoryListing listing = Listings.Of(1);
        _provider.Answer(new Listed(listing));
        await _panel.LoadAsync(Listings.Here);

        _panel.Dispose();

        Assert.True(Listings.IsDisposed(listing));
        Assert.Empty(_panel.Rows);
    });

    public void Dispose() => _panel.Dispose();

    private string[] Names() => [.. _panel.Rows.Select(row => row.Name)];
}
