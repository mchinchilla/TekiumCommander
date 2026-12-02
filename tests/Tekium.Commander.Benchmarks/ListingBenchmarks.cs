using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.FileSystem;

namespace Tekium.Commander.Benchmarks;

/// <summary>Listing 100 000 entries through the port, as the panel does. Warm: pooled chunks are reused.</summary>
[MemoryDiagnoser]
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "BenchmarkDotNet requires public benchmark classes.")]
public class ListingBenchmarks
{
    [SuppressMessage("Performance", "CA1859:Use concrete types when possible", Justification = "Measures through the port, as the panel calls it.")]
    private IFileSystemProvider _provider = null!;
    private VfsPath _path;

    [GlobalSetup]
    public void Setup()
    {
        _provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
        _path = VfsPath.Local(BenchmarkDirectory.Ensure());
    }

    [Benchmark]
    public async Task<int> List100k()
    {
        ListResult result = await _provider.ListAsync(_path, CancellationToken.None).ConfigureAwait(false);
        using DirectoryListing listing = ((Listed)result.Value!).Listing;
        return listing.Count;
    }
}
