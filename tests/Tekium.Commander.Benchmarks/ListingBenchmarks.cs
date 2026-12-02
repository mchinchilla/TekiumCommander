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

    [GlobalSetup]
    public void Setup()
    {
        _provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs(), DirectoryReaders.NamesForCurrentOs());
        _path = VfsPath.Local(BenchmarkDirectory.Ensure());
    }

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
