using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Benchmarks;
using Tekium.Commander.FileSystem;

// `--only <name>` runs a single benchmark, to measure it without the others' heap and pool state.
int only = Array.IndexOf(args, "--only");
string? wanted = only >= 0 && only + 1 < args.Length ? args[only + 1] : null;
bool quick = args.Contains("--quick");
var failures = new List<string>();

// SFTP over a slow link, informative and on demand only: it needs Docker (docs/adr/0023 §4).
if (wanted == SftpBenchmark.Name)
{
    return Report(await SftpBenchmark.RunAsync(args).ConfigureAwait(false));
}

// The 1 GB copy against cp alone. In a full run it goes last: its gigabytes of page cache would evict the cached
// state of the listing directory and change what the listing benchmarks measure (docs/adr/0011).
if (wanted == CopyBenchmark.Name)
{
    return Report(await CopyBenchmark.RunAsync(quick).ConfigureAwait(false));
}

// Compare by content against cmp, on demand and informative: it leaves 2 GB in the temporary folder (docs/adr/0062).
if (wanted == CompareBenchmark.Name)
{
    return Report(await CompareBenchmark.RunAsync(quick).ConfigureAwait(false));
}

// Find files against find and grep, on demand: it generates its tree the first time (docs/adr/0059).
if (wanted == SearchBenchmark.Name)
{
    return Report(await SearchBenchmark.RunAsync(args, quick).ConfigureAwait(false));
}

// 1) Cold allocations, first thing in a fresh process so the array pools are empty. A warm benchmark reuses
//    pooled chunks and would hide this cost.
string directory = BenchmarkDirectory.Ensure();
var provider = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
long before = GC.GetTotalAllocatedBytes(precise: true);
ListResult cold = await provider.ListAsync(VfsPath.Local(directory), CancellationToken.None).ConfigureAwait(false);
long coldAllocated = GC.GetTotalAllocatedBytes(precise: true) - before;
using (DirectoryListing listing = ((Listed)cold.Value!).Listing)
{
    Console.WriteLine($"budget: cold listing of {listing.Count} entries allocated {coldAllocated / 1024.0 / 1024.0:F2} MB (budget {Budgets.List100kAllocatedBytes / 1024.0 / 1024.0:F0} MB)");
}

if (coldAllocated > Budgets.List100kAllocatedBytes)
{
    failures.Add($"cold allocations {coldAllocated} B > {Budgets.List100kAllocatedBytes} B");
}

// 2) Time, warm, with BenchmarkDotNet. In-process toolchain: BenchmarkDotNet 0.15.8 does not recognize net11.0
//    when generating its child project (NotImplementedException in the SDK validator). Revisit when a stable
//    release supports .NET 11.
//    Arguments are not forwarded: a CLI-defined job would use the default toolchain and crash. `--quick` runs a dry job
//    (one iteration) to check the plumbing, not the numbers.
Job job = quick ? Job.Dry : Job.Default;
IConfig config = DefaultConfig.Instance.AddJob(job.WithToolchain(InProcessEmitToolchain.Instance));

if (wanted is not null)
{
    config = config.AddFilter(new NameFilter(name => name.EndsWith(wanted, StringComparison.Ordinal)));
}
Summary summary = BenchmarkRunner.Run<ListingBenchmarks>(config);
foreach (BenchmarkReport report in summary.Reports)
{
    if (report.ResultStatistics is null)
    {
        failures.Add($"{report.BenchmarkCase.Descriptor.WorkloadMethod.Name} produced no result");
        continue;
    }

    string name = report.BenchmarkCase.Descriptor.WorkloadMethod.Name;
    var mean = TimeSpan.FromTicks((long)(report.ResultStatistics.Mean / 100));
    if (name == nameof(ListingBenchmarks.TypeAheadMiss100k))
    {
        Console.WriteLine($"budget: {name} mean {mean.TotalMilliseconds:F2} ms (budget {Budgets.TypeAheadMiss100k.TotalMilliseconds:F0} ms)");
        if (mean > Budgets.TypeAheadMiss100k)
        {
            failures.Add($"{name} mean {mean.TotalMilliseconds:F2} ms > {Budgets.TypeAheadMiss100k.TotalMilliseconds} ms");
        }

        continue;
    }

    if (name != nameof(ListingBenchmarks.NamesAndSort100k))
    {
        // The full listing arrives after the first frame (docs/adr/0012) and its time depends on whether the files
        // have live vnodes (docs/adr/0011): reported so a regression shows, not asserted.
        Console.WriteLine($"budget: {name} mean {mean.TotalMilliseconds:F1} ms (reported, no budget)");
        continue;
    }

    Console.WriteLine($"budget: {name} mean {mean.TotalMilliseconds:F1} ms (budget {Budgets.NamesAndSort100k.TotalMilliseconds:F0} ms)");
    if (mean > Budgets.NamesAndSort100k)
    {
        failures.Add($"{name} mean {mean.TotalMilliseconds:F1} ms > {Budgets.NamesAndSort100k.TotalMilliseconds} ms");
    }
}

if (wanted is null)
{
    failures.AddRange(await CopyBenchmark.RunAsync(quick).ConfigureAwait(false));
}

return Report(failures);

static int Report(List<string> failures)
{
    foreach (string failure in failures)
    {
        Console.Error.WriteLine($"BUDGET EXCEEDED: {failure}");
    }

    return failures.Count == 0 ? 0 : 1;
}
