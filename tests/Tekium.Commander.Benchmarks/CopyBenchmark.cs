using System.Diagnostics;
using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.Core.Modules;
using Tekium.Commander.Core.Transfers;
using Tekium.Commander.FileSystem;
using Tekium.Commander.Operations;

namespace Tekium.Commander.Benchmarks;

/// <summary>
/// PLAN.md §4: a 1 GB copy at no less than 85 % of the native <c>cp</c> throughput. Hand-timed, not BenchmarkDotNet:
/// a few long rounds, alternating which goes first, each validated before it counts (a copy that fails fast would pass
/// any throughput budget). Same volume, source cached (just written or read), no fsync on either side: the best case.
/// </summary>
internal static class CopyBenchmark
{
    public const string Name = "Copy1GB";

    private const long Size = 1L << 30;
    private const int Rounds = 7;

    /// <summary>
    /// A Debug build measures unoptimized code, not the copy. Read at run time (the benchmarks are outside the
    /// no-reflection projects), so both configurations compile the same code.
    /// </summary>
    private static bool Optimized =>
        typeof(CopyBenchmark).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false) is not [DebuggableAttribute { IsJITOptimizerDisabled: true }];

    /// <returns>Failures; empty when within budget.</returns>
    public static async Task<List<string>> RunAsync(bool quick)
    {
        List<string> failures = [];
        if (!Optimized)
        {
            failures.Add($"{Name}: not measured, Debug build (run with -c Release)");
            return failures;
        }

        if (OperatingSystem.IsWindows())
        {
            failures.Add($"{Name}: not measured, no native cp on Windows");
            return failures;
        }

        string directory = Environment.GetEnvironmentVariable("TEKIUM_COPY_DIR") ?? Path.Combine(Path.GetTempPath(), "tekium-bench-copy");
        Directory.CreateDirectory(directory);
        string source = Path.Combine(directory, "source.bin");
        string target = Path.Combine(directory, "target", "source.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Remove(target);
        long free = new DriveInfo(directory).AvailableFreeSpace;
        if (free < 3 * Size && !(File.Exists(source) && new FileInfo(source).Length == Size && free >= 2 * Size))
        {
            failures.Add($"{Name}: not measured, {free / (1 << 20)} MB free in {directory}");
            return failures;
        }

        EnsureSource(source);
        var catalog = new ModuleCatalog();
        catalog.Load(new LocalFileSystemModule());
        string cp = OperatingSystem.IsLinux() ? "cp" : "/bin/cp";
        // GNU cp clones or copies in the kernel where it can; a clone is not a copy and could never be matched.
        string[] cpArguments = OperatingSystem.IsLinux() ? ["--reflink=never", source, target] : [source, target];

        // Warm-up, untimed: page cache, JIT, the cp binary. Its copies are also compared byte for byte, so a fast
        // number can never come from a wrong copy.
        await EngineAsync(catalog, source, target, failures, verify: true).ConfigureAwait(false);
        Native(cp, cpArguments, target, failures, verify: true);
        if (failures.Count > 0)
        {
            return failures;
        }

        int rounds = quick ? 1 : Rounds;
        var engine = new double[rounds];
        var native = new double[rounds];
        for (int round = 0; round < rounds; round++)
        {
            // Alternate who goes first, so neither always inherits the other's dirty pages.
            if (round % 2 == 0)
            {
                engine[round] = await EngineAsync(catalog, source, target, failures).ConfigureAwait(false);
                native[round] = Native(cp, cpArguments, target, failures);
            }
            else
            {
                native[round] = Native(cp, cpArguments, target, failures);
                engine[round] = await EngineAsync(catalog, source, target, failures).ConfigureAwait(false);
            }

            if (failures.Count > 0)
            {
                return failures;
            }
        }

        double spawn = SpawnCost();
        double engineMedian = Median(engine);
        double nativeMedian = Median(native);
        double ratio = nativeMedian / engineMedian;
        Console.WriteLine($"budget: {Name} engine median {engineMedian:F0} ms ({Size / engineMedian / 1e6:F2} GB/s), " +
            $"cp median {nativeMedian:F0} ms ({Size / nativeMedian / 1e6:F2} GB/s, of which ~{spawn:F1} ms starting the process); " +
            $"ratio {ratio:P1} (budget {Budgets.Copy1GbVersusCp:P0}); rounds {rounds}");
        Console.WriteLine($"  engine ms: {string.Join(", ", engine.Select(e => e.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))}");
        Console.WriteLine($"  cp ms:     {string.Join(", ", native.Select(e => e.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))}");
        if (quick)
        {
            Console.WriteLine($"  {Name}: --quick, not asserted");
        }
        else if (ratio < Budgets.Copy1GbVersusCp)
        {
            failures.Add($"{Name} at {ratio:P1} of cp < {Budgets.Copy1GbVersusCp:P0}");
        }
        else if ((nativeMedian - spawn) / engineMedian < Budgets.Copy1GbVersusCp)
        {
            failures.Add($"{Name} passes only thanks to cp's process start ({spawn:F1} ms)");
        }

        return failures;
    }

    /// <summary>One copy through the engine, as F5 runs it; the target removed afterwards, untimed.</summary>
    private static async Task<double> EngineAsync(ModuleCatalog catalog, string source, string target, List<string> failures, bool verify = false)
    {
        Settle();
        var observer = new StrictObserver();
        long start = Stopwatch.GetTimestamp();
        OperationReport report = await OperationRunner.RunAsync(
            new CopyRequest([VfsPath.Local(source)], VfsPath.Local(Path.GetDirectoryName(target)!)),
            catalog,
            observer,
            TimeProvider.System,
            CancellationToken.None).ConfigureAwait(false);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (report.End != OperationEnd.Completed || report.Done != 1 || report.Failed.Count > 0 || report.Skipped.Count > 0 || observer.Conflicted)
        {
            failures.Add($"{Name}: engine copy did not complete cleanly (end {report.End}, done {report.Done}, failed {report.Failed.Count}, skipped {report.Skipped.Count})");
        }

        Check("engine", target, failures);
        if (verify)
        {
            Compare("engine", source, target, failures);
        }

        Remove(target);
        return elapsed;
    }

    private static double Native(string cp, string[] arguments, string target, List<string> failures, bool verify = false)
    {
        Settle();
        var info = new ProcessStartInfo(cp) { UseShellExecute = false };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        long start = Stopwatch.GetTimestamp();
        using (Process process = Process.Start(info)!)
        {
            process.WaitForExit();
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (process.ExitCode != 0)
            {
                failures.Add($"{Name}: cp exited with {process.ExitCode}");
            }

            Check("cp", target, failures);
            if (verify)
            {
                Compare("cp", arguments[^2], target, failures);
            }

            Remove(target);
            return elapsed;
        }
    }

    private static void Check(string who, string target, List<string> failures)
    {
        var file = new FileInfo(target);
        if (!file.Exists || file.Length != Size)
        {
            failures.Add($"{Name}: {who} target is {(file.Exists ? file.Length + " bytes" : "missing")}");
        }
    }

    private static void Compare(string who, string source, string target, List<string> failures)
    {
        using FileStream a = File.OpenRead(source);
        using FileStream b = File.OpenRead(target);
        var left = new byte[1 << 20];
        var right = new byte[1 << 20];
        while (true)
        {
            int read = a.ReadAtLeast(left, left.Length, throwOnEndOfStream: false);
            int other = b.ReadAtLeast(right, right.Length, throwOnEndOfStream: false);
            if (read != other || !left.AsSpan(0, read).SequenceEqual(right.AsSpan(0, other)))
            {
                failures.Add($"{Name}: {who} copy differs from the source");
                return;
            }

            if (read == 0)
            {
                return;
            }
        }
    }

    /// <summary>Flushes dirty pages, untimed, so each round starts from the same state.</summary>
    private static void Settle()
    {
        using Process sync = Process.Start(new ProcessStartInfo("sync") { UseShellExecute = false })!;
        sync.WaitForExit();
    }

    private static double SpawnCost()
    {
        var samples = new double[5];
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            using Process process = Process.Start(new ProcessStartInfo("true") { UseShellExecute = false })!;
            process.WaitForExit();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        return Median(samples);
    }

    private static double Median(double[] values)
    {
        double[] sorted = [.. values];
        Array.Sort(sorted);
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static void Remove(string target)
    {
        File.Delete(target);
        if (File.Exists(target))
        {
            throw new InvalidOperationException($"could not remove {target}");
        }
    }

    /// <summary>Incompressible, deterministic content, written once and reused across runs.</summary>
    private static void EnsureSource(string source)
    {
        if (File.Exists(source) && new FileInfo(source).Length == Size)
        {
            return;
        }

        Console.WriteLine($"bench: writing {Size >> 20} MB to {source} ...");
        var buffer = new byte[1 << 20];
        ulong state = 0x9E3779B97F4A7C15;
        using FileStream stream = File.Create(source);
        for (long written = 0; written < Size; written += buffer.Length)
        {
            for (int i = 0; i < buffer.Length; i += 8)
            {
                // xorshift64: no RNG state to seed, the same bytes everywhere.
                state ^= state << 13;
                state ^= state >> 7;
                state ^= state << 17;
                BitConverter.TryWriteBytes(buffer.AsSpan(i), state);
            }

            stream.Write(buffer);
        }
    }

    /// <summary>A conflict means a leftover target: the round is invalid, so it is cancelled and reported.</summary>
    private sealed class StrictObserver : IOperationObserver
    {
        public bool Conflicted { get; private set; }

        public void Progress(in OperationProgress progress)
        {
        }

        public ValueTask<ConflictAnswer> ConflictAsync(EntrySnapshot existing, EntrySnapshot incoming, CancellationToken cancellationToken)
        {
            Conflicted = true;
            return ValueTask.FromResult(new ConflictAnswer(ConflictAction.Cancel, ForAll: true));
        }
    }
}
