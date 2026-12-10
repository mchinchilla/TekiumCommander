using System.Diagnostics;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Paths;
using Tekium.Commander.Core.Search;
using Tekium.Commander.Operations.Search;

namespace Tekium.Commander.App.ViewModels;

/// <summary>
/// Find files, Alt+F7 (docs/adr/0059), as Total Commander's: names and text, in one or more folders, as deep as asked.
/// The walk runs on the pool; what it finds reaches the list in batches, ten times a second at most.
/// </summary>
internal sealed partial class SearchViewModel : ObservableObject
{
    /// <summary>How often found files reach the list while a search runs.</summary>
    internal static readonly TimeSpan Batch = TimeSpan.FromMilliseconds(100);

    /// <summary>Levels offered below "current folder only".</summary>
    private const int DeepestChoice = 9;

    private readonly ModuleCatalog _catalog;
    private readonly Func<VfsPath> _current;
    private CancellationTokenSource? _running;
    private VfsPath _origin;
    private string _searched = string.Empty;

    public SearchViewModel(Strings strings, ModuleCatalog catalog, Func<VfsPath> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        Strings = strings;
        _catalog = catalog;
        _current = current;
        Places = VfsPaths.Display(current());
        BuildDepths();
        strings.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Lets go of the app's strings once the window closes: they outlive it, and would keep every result alive.</summary>
    public void Detach()
    {
        Stop();
        Strings.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => BuildDepths();

    public Strings Strings { get; }

    [ObservableProperty]
    public partial string Names { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool NamesRegex { get; set; }

    [ObservableProperty]
    public partial string Places { get; set; }

    /// <summary>0: all levels; 1: the folder only; n: n − 1 levels below it.</summary>
    [ObservableProperty]
    public partial int DepthIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Depths { get; private set; } = [];

    [ObservableProperty]
    public partial bool FindText { get; set; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CaseSensitive { get; set; }

    [ObservableProperty]
    public partial bool WholeWords { get; set; }

    [ObservableProperty]
    public partial bool TextRegex { get; set; }

    [ObservableProperty]
    public partial bool NotContaining { get; set; }

    [ObservableProperty]
    public partial bool Utf8 { get; set; } = true;

    [ObservableProperty]
    public partial bool Utf16 { get; set; }

    [ObservableProperty]
    public partial bool Latin1 { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartLabel))]
    public partial bool IsSearching { get; private set; }

    /// <summary>What is wrong with what was typed; empty when nothing is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    /// <summary>How many were found.</summary>
    [ObservableProperty]
    public partial string Found { get; private set; } = string.Empty;

    /// <summary>How many folders were read.</summary>
    [ObservableProperty]
    public partial string Folders { get; private set; } = string.Empty;

    /// <summary>How many folders or files could not be read; empty when none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    public partial string Unread { get; private set; } = string.Empty;

    public bool HasUnread => Unread.Length > 0;

    /// <summary>
    /// The text the results were found by, as it was searched: a viewer opened on one of them goes on from it
    /// (docs/adr/0061). Null when the search was by name only, or for files that do not hold the text.
    /// </summary>
    public ContentQuery? SearchedText { get; private set; }

    /// <summary>Whether there is anything to show in a tab.</summary>
    [ObservableProperty]
    public partial bool CanFeed { get; set; }

    [ObservableProperty]
    public partial string Progress { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial SearchResult? Selected { get; set; }

    public AvaloniaList<SearchResult> Results { get; } = [];

    public string StartLabel => IsSearching ? Strings.SearchStop : Strings.SearchStart;

    /// <summary>The last search ended (tests wait for it).</summary>
    public Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>Starts a search, or stops the one running.</summary>
    public void StartOrStop()
    {
        if (IsSearching)
        {
            Stop();
        }
        else
        {
            Settled = SearchAsync();
        }
    }

    public void Stop() => _running?.Cancel();

    /// <summary>Clears the results for another search; the fields stay as typed.</summary>
    public void Clear()
    {
        Stop();
        Results.Clear();
        CanFeed = false;
        Found = Folders = Unread = Progress = Problem = string.Empty;
    }

    private async Task SearchAsync()
    {
        Problem = string.Empty;
        if (!TryBuild(out SearchQuery? query, out List<(IFileSystemProvider Provider, VfsPath Root)>? roots))
        {
            return;
        }

        Results.Clear();
        CanFeed = false;
        Selected = null;
        _origin = roots[0].Root;
        _searched = Names.Trim() is { Length: > 0 } names ? names : "*";
        SearchedText = query.Content is { } content && !query.NotContaining ? content.Query : null;
        using var running = new CancellationTokenSource();
        _running = running;
        IsSearching = true;
        var collector = new SearchCollector();
        var progress = new SearchProgress();
        long started = Stopwatch.GetTimestamp();
        try
        {
            Task walk = Task.Run(async () =>
            {
                foreach ((IFileSystemProvider provider, VfsPath root) in roots)
                {
                    await FileSearch.RunAsync(provider, root, query, collector, progress, running.Token).ConfigureAwait(false);
                }
            }, CancellationToken.None);
            while (!walk.IsCompleted)
            {
                await Task.WhenAny(walk, Task.Delay(Batch, CancellationToken.None));
                Show(collector, progress, searching: true);
            }

            await walk;
        }
        finally
        {
            _running = null;
            IsSearching = false;
        }

        Show(collector, progress, searching: false);
        Progress = Strings.SearchDone((int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        Selected ??= Results.Count > 0 ? Results[0] : null;
    }

    /// <summary>
    /// What was found so far, to show as a folder in a tab (docs/adr/0060); a search still running stops there. Null
    /// with nothing found.
    /// </summary>
    public FoundList? Feed()
    {
        Stop();
        if (Results.Count == 0)
        {
            return null;
        }

        var items = new VfsPath[Results.Count];
        for (int i = 0; i < items.Length; i++)
        {
            items[i] = Results[i].Path;
        }

        return new FoundList(_searched, _origin, items);
    }

    private void Show(SearchCollector collector, SearchProgress progress, bool searching)
    {
        List<(VfsPath Path, bool IsDirectory)> found = collector.Take();
        if (found.Count > 0)
        {
            var batch = new SearchResult[found.Count];
            for (int i = 0; i < batch.Length; i++)
            {
                batch[i] = new SearchResult(found[i].Path, found[i].IsDirectory, VfsPaths.Display(found[i].Path));
            }

            Results.AddRange(batch);
        }

        CanFeed = Results.Count > 0;
        Found = Strings.SearchFound(Results.Count);
        Folders = Strings.SearchFolders(Clamp(progress.Folders));
        Unread = progress.Unread > 0 ? Strings.SearchUnread(Clamp(progress.Unread)) : string.Empty;
        if (searching)
        {
            Progress = Strings.SearchSearching(VfsPaths.Display(progress.Current));
        }
    }

    private static int Clamp(long count) => (int)Math.Min(count, int.MaxValue);

    private bool TryBuild(
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SearchQuery? query,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<(IFileSystemProvider Provider, VfsPath Root)>? roots)
    {
        query = null;
        roots = null;
        NameMatcherResult named = NameMatcher.Create(Names, NamesRegex);
        NameMatcher? names = named switch
        {
            NameMatcherReady ready => ready.Matcher,
            NamePatternInvalid => null,
        };
        if (names is null)
        {
            Problem = named switch
            {
                NamePatternInvalid invalid => Strings.SearchErrorPattern(invalid.Reason),
                NameMatcherReady => string.Empty,
            };
            return false;
        }

        ContentMatcher? content = null;
        if (FindText)
        {
            SearchEncodings encodings = (Utf8 ? SearchEncodings.Utf8 : SearchEncodings.None)
                | (Utf16 ? SearchEncodings.Utf16 : SearchEncodings.None)
                | (Latin1 ? SearchEncodings.Latin1 : SearchEncodings.None);
            ContentMatcherResult created = ContentMatcher.Create(new ContentQuery(Text, CaseSensitive, WholeWords && !TextRegex, TextRegex, encodings));
            content = created switch
            {
                ContentMatcherReady ready => ready.Matcher,
                ContentPatternInvalid => null,
            };
            if (content is null)
            {
                Problem = created switch
                {
                    ContentPatternInvalid { Reason: { } reason } => Strings.SearchErrorPattern(reason),
                    ContentPatternInvalid => string.IsNullOrEmpty(Text) ? Strings.SearchErrorText : Strings.SearchErrorEncoding,
                    ContentMatcherReady => string.Empty,
                };
                return false;
            }
        }

        var places = new List<(IFileSystemProvider, VfsPath)>();
        VfsPath current = _current();
        var defaults = new AddressDefaults(Environment.UserName, _catalog);
        foreach (Range range in Places.AsSpan().Split(';'))
        {
            string typed = Places[range].Trim();
            if (typed.Length == 0)
            {
                continue;
            }

            if (VfsPaths.FromTyped(current, typed, defaults) is not TypedPath { Path: var root }
                || !_catalog.TryGetFileSystem(root.Scheme, out IFileSystemProvider? provider))
            {
                Problem = Strings.SearchErrorFolder(typed);
                return false;
            }

            places.Add((provider, root));
        }

        // Nothing typed: the active panel's folder, as the field first shows it.
        if (places.Count == 0)
        {
            if (!_catalog.TryGetFileSystem(current.Scheme, out IFileSystemProvider? here))
            {
                Problem = Strings.SearchErrorFolder(VfsPaths.Display(current));
                return false;
            }

            places.Add((here, current));
        }

        query = new SearchQuery(names, content, FindText && NotContaining, DepthIndex <= 0 ? -1 : DepthIndex - 1);
        roots = places;
        return true;
    }

    private void BuildDepths()
    {
        int keep = DepthIndex;
        var depths = new string[DeepestChoice + 2];
        depths[0] = Strings.SearchDepthAll;
        depths[1] = Strings.SearchDepthNone;
        for (int level = 1; level <= DeepestChoice; level++)
        {
            depths[level + 1] = Strings.SearchDepthLevels(level);
        }

        Depths = depths;
        DepthIndex = keep;
        OnPropertyChanged(nameof(StartLabel));
    }
}
