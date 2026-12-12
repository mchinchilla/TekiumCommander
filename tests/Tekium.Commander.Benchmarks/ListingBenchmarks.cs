using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using BenchmarkDotNet.Attributes;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Core.Listing;
using Tekium.Commander.FileSystem;

namespace Tekium.Commander.Benchmarks;

/// <summary>Listing 100 000 entries through the port, as the panel does. Warm: pooled chunks are reused.</summary>
[MemoryDiagnoser]
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "BenchmarkDotNet requires public benchmark classes.")]
public class ListingBenchmarks
{
    [SuppressMessage("Performance", "CA1859:Use concrete types when possible", Justification = "Measures through the port, as the panel calls it.")]
    private IFileSystemProvider _provider = null!;
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-ES").CompareInfo;
    private VfsPath _path;
    private DirectoryListing? _listing;
    private SortedView? _view;

    [GlobalSetup]
    public void Setup()
    {
        _provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs(), DirectoryReaders.NamesForCurrentOs());
        _path = VfsPath.Local(BenchmarkDirectory.Ensure());
        ListResult result = _provider.ListAsync(_path, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        _listing = ((Listed)result.Value!).Listing;
        _view = SortedView.Create(_listing, SortSpec.ByName, ViewFilter.Default, Spanish);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _view?.Dispose();
        _listing?.Dispose();
    }

    /// <summary>
    /// The worst keystroke of typing ahead (docs/adr/0026), on the UI thread: a prefix no name starts with, sharing its
    /// first letter with the most names (f: factura, foto, final, a fifth of the rows), so every row is looked at and a
    /// fifth of them compared in full.
    /// </summary>
    [Benchmark]
    public int TypeAheadMiss100k() => _view!.FindByPrefix("fz", 0);

    /// <summary>
    /// Shift+F2 (docs/adr/0063) on the UI thread, 100 000 files against the same 100 000: every name pairs up, so
    /// every merge step compares two names in full. Reported, no budget.
    /// </summary>
    [Benchmark]
    public int CompareFolders100k() => FolderComparer.Compare(_listing!, _view!, _listing!, _view!).Same;

    /// <summary>A prefix whose first letter no name has: the sort-key lead byte rules every row out.</summary>
    [Benchmark]
    public int TypeAheadMissLetter100k() => _view!.FindByPrefix("zzq", 0);

    /// <summary>What navigating costs before the first frame: list, then filter and sort by name (natural, es-ES).</summary>
    [Benchmark]
    public async Task<int> ListAndSort100k()
    {
        ListResult result = await _provider.ListAsync(_path, CancellationToken.None).ConfigureAwait(false);
        using DirectoryListing listing = ((Listed)result.Value!).Listing;
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);
        return view.Count;
    }

    /// <summary>The names-only first look of a large directory (docs/adr/0012): names, then filter and sort by name.</summary>
    [Benchmark]
    public async Task<int> NamesAndSort100k()
    {
        ListResult result = await _provider.ListNamesAsync(_path, CancellationToken.None).ConfigureAwait(false);
        using DirectoryListing listing = ((Listed)result.Value!).Listing;
        using SortedView view = SortedView.Create(listing, SortSpec.ByName, ViewFilter.Default, Spanish);
        return view.Count;
    }

    [Benchmark]
    public async Task<int> List100k()
    {
        ListResult result = await _provider.ListAsync(_path, CancellationToken.None).ConfigureAwait(false);
        using DirectoryListing listing = ((Listed)result.Value!).Listing;
        return listing.Count;
    }
}
