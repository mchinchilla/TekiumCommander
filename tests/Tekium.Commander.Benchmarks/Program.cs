using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Listing;
using Tekium.Commander.Benchmarks;
using Tekium.Commander.FileSystem;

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

var failures = new List<string>();
if (coldAllocated > Budgets.List100kAllocatedBytes)
{
    failures.Add($"cold allocations {coldAllocated} B > {Budgets.List100kAllocatedBytes} B");
}

// 2) Time, warm, with BenchmarkDotNet. In-process toolchain: BenchmarkDotNet 0.15.8 does not recognize net11.0
//    when generating its child project (NotImplementedException in the SDK validator). Revisit when a stable
//    release supports .NET 11.
//    Arguments are not forwarded: a CLI-defined job would use the default toolchain and crash. `--quick` runs a dry job
//    (one iteration) to check the plumbing, not the numbers.
Job job = args.Contains("--quick") ? Job.Dry : Job.Default;
IConfig config = DefaultConfig.Instance.AddJob(job.WithToolchain(InProcessEmitToolchain.Instance));
Summary summary = BenchmarkRunner.Run<ListingBenchmarks>(config);
foreach (BenchmarkReport report in summary.Reports)
{
    if (report.ResultStatistics is null)
    {
        failures.Add($"{report.BenchmarkCase.Descriptor.WorkloadMethod.Name} produced no result");
        continue;
    }

    var mean = TimeSpan.FromTicks((long)(report.ResultStatistics.Mean / 100));
    Console.WriteLine($"budget: {report.BenchmarkCase.Descriptor.WorkloadMethod.Name} mean {mean.TotalMilliseconds:F1} ms (budget {Budgets.List100k.TotalMilliseconds:F0} ms)");
    if (mean > Budgets.List100k)
    {
        failures.Add($"mean {mean.TotalMilliseconds:F1} ms > {Budgets.List100k.TotalMilliseconds} ms");
    }
}

foreach (string failure in failures)
{
    await Console.Error.WriteLineAsync($"BUDGET EXCEEDED: {failure}").ConfigureAwait(false);
}

return failures.Count == 0 ? 0 : 1;
